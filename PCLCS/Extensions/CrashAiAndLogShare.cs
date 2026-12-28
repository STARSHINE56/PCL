using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// AI 崩溃分析（OpenAI 兼容协议）与 mclo.gs 日志一键上传服务。
/// </summary>
public static class CrashAiAndLogShare {

    private static readonly HttpClient SharedHttp = new() {
        Timeout = TimeSpan.FromSeconds(60)
    };

    public sealed class LogShareResult {
        public bool Success { get; set; }
        public string Url { get; set; } = "";
        public string Error { get; set; } = "";
    }

    public sealed class AiAnalysisResult {
        public bool Success { get; set; }
        public string Content { get; set; } = "";
        public string Error { get; set; } = "";
    }

    /// <summary>
    /// 上传日志文本至 mclo.gs，返回公开分享链接。
    /// </summary>
    public static async Task<LogShareResult> UploadToMclogsAsync(string logContent, CancellationToken ct = default) {
        if (string.IsNullOrWhiteSpace(logContent)) {
            return new LogShareResult { Success = false, Error = "日志内容为空，无法上传。" };
        }
        try {
            // 截断超大日志避免超出 mclo.gs 限制（保留尾部关键信息）
            string payload = logContent.Length > 250_000
                ? logContent.Substring(logContent.Length - 250_000)
                : logContent;

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.mclo.gs/1/log") {
                Content = new FormUrlEncodedContent(new[] {
                    new KeyValuePair<string, string>("content", payload)
                })
            };
            req.Headers.UserAgent.ParseAdd("PCL-Enhanced/1.0");

            using var resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            var json = JObject.Parse(body);
            bool ok = json["success"]?.Value<bool>() ?? false;
            if (ok) {
                return new LogShareResult {
                    Success = true,
                    Url = json["url"]?.Value<string>() ?? ""
                };
            }
            return new LogShareResult {
                Success = false,
                Error = json["error"]?.Value<string>() ?? $"HTTP {(int)resp.StatusCode}"
            };
        } catch (Exception ex) {
            return new LogShareResult { Success = false, Error = ex.Message };
        }
    }

    /// <summary>
    /// 从多个崩溃/日志文件中汇总脱敏后的关键日志片段。
    /// </summary>
    public static string BuildSanitizedLogDigest(IEnumerable<string> filePaths, int maxTotalChars = 16000) {
        var sb = new StringBuilder();
        foreach (string path in filePaths) {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            try {
                string name = Path.GetFileName(path);
                string text = File.ReadAllText(path, Encoding.UTF8);
                // 简单脱敏 Windows 用户名路径与潜在 Token
                text = Regex.Replace(text, @"C:\\Users\\[^\\/\r\n]+", @"C:\Users\***", RegexOptions.IgnoreCase);
                text = Regex.Replace(text, @"--accessToken\s+\S+", "--accessToken ***", RegexOptions.IgnoreCase);

                sb.AppendLine($"===== {name} =====");
                if (text.Length > 6000) {
                    // 保留头部 2000 字符（环境/堆栈头）+ 尾部 4000 字符（崩溃点）
                    sb.AppendLine(text.Substring(0, 2000));
                    sb.AppendLine("... [已省略中间部分] ...");
                    sb.AppendLine(text.Substring(text.Length - 4000));
                } else {
                    sb.AppendLine(text);
                }
                if (sb.Length >= maxTotalChars) break;
            } catch {
                // 忽略单个无法读取的文件
            }
        }
        string result = sb.ToString();
        return result.Length > maxTotalChars ? result.Substring(0, maxTotalChars) : result;
    }

    /// <summary>
    /// 调用 OpenAI 兼容接口进行 Minecraft 崩溃深度分析。
    /// </summary>
    public static async Task<AiAnalysisResult> AnalyzeCrashWithAiAsync(
        string apiBaseUrl,
        string apiKey,
        string model,
        string ruleSummary,
        string logDigest,
        string? instanceInfo = null,
        CancellationToken ct = default) {

        if (string.IsNullOrWhiteSpace(apiKey)) {
            return new AiAnalysisResult {
                Success = false,
                Error = "尚未配置 AI API Key。请前往「更多 → 百宝箱 → AI 崩溃分析配置」填写 Base URL、API Key 与模型名称。"
            };
        }

        string endpoint = NormalizeChatEndpoint(apiBaseUrl);
        string useModel = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model.Trim();

        try {
            var userPrompt = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(instanceInfo)) {
                userPrompt.AppendLine($"【实例信息】{instanceInfo}");
            }
            if (!string.IsNullOrWhiteSpace(ruleSummary)) {
                userPrompt.AppendLine($"【启动器规则初步判断】\n{ruleSummary}\n");
            }
            userPrompt.AppendLine("【崩溃与运行日志摘录】");
            userPrompt.AppendLine(string.IsNullOrWhiteSpace(logDigest) ? "(无可用日志文件)" : logDigest);

            var payload = new {
                model = useModel,
                temperature = 0.2,
                messages = new[] {
                    new {
                        role = "system",
                        content = "你是资深 Minecraft Java 版崩溃排查专家。请根据用户提供的日志，用简洁中文输出：\n1. 核心崩溃原因（直指根因，不废话）\n2. 疑似问题 Mod / 加载器 / Java / 显卡组件（给出具体文件名或模组 ID）\n3. 按优先级排列的可执行修复步骤（1-4 步）。\n如果日志不足以确定原因，请明确说明缺少什么信息。"
                    },
                    new {
                        role = "user",
                        content = userPrompt.ToString()
                    }
                }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) {
                Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            req.Headers.UserAgent.ParseAdd("PCL-Enhanced/1.0");

            using var resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) {
                return new AiAnalysisResult {
                    Success = false,
                    Error = $"API 请求失败（HTTP {(int)resp.StatusCode}）：{(body.Length > 300 ? body.Substring(0, 300) : body)}"
                };
            }

            var json = JObject.Parse(body);
            string? answer = json["choices"]?[0]?["message"]?["content"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(answer)) {
                return new AiAnalysisResult { Success = false, Error = "模型返回内容为空。" };
            }
            return new AiAnalysisResult { Success = true, Content = answer.Trim() };
        } catch (Exception ex) {
            return new AiAnalysisResult { Success = false, Error = $"请求异常：{ex.Message}" };
        }
    }

    public static async Task<AiAnalysisResult> TestAiConnectionAsync(string apiBaseUrl, string apiKey, string model, CancellationToken ct = default) {
        return await AnalyzeCrashWithAiAsync(
            apiBaseUrl, apiKey, model,
            "连通性测试",
            "请仅回复“连接成功”四个字。",
            "Test",
            ct).ConfigureAwait(false);
    }

    private static string NormalizeChatEndpoint(string baseUrl) {
        string url = string.IsNullOrWhiteSpace(baseUrl) ? "https://api.openai.com/v1" : baseUrl.Trim().TrimEnd('/');
        if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return url;
        return url + "/chat/completions";
    }
}
