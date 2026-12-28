using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 对接 STARSHINE56/PCL GitHub Releases 的自动检查更新、下载校验与 --update 自替换重启服务。
/// </summary>
public static class GitHubUpdateService {

    public const string CurrentEnhancedVersion = "1.0.1";
    public const string RepoOwnerAndName = "STARSHINE56/PCL";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient() {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PCL2-Enhanced/1.0.1 (+https://github.com/STARSHINE56/PCL)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public sealed class ReleaseCheckResult {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; } = "";
        public bool HasUpdate { get; set; }
        public string CurrentVersion { get; set; } = CurrentEnhancedVersion;
        public string LatestVersion { get; set; } = "";
        public string LatestTag { get; set; } = "";
        public string ReleaseTitle { get; set; } = "";
        public string ReleaseNotes { get; set; } = "";
        public string HtmlUrl { get; set; } = "";
        public string AssetDownloadUrl { get; set; } = "";
        public string AssetName { get; set; } = "";
        public long AssetSize { get; set; }
        public string PublishedAt { get; set; } = "";
    }

    public static async Task<ReleaseCheckResult> CheckLatestReleaseAsync(CancellationToken ct = default) {
        try {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{RepoOwnerAndName}/releases/latest");
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) {
                return new ReleaseCheckResult {
                    Success = false,
                    ErrorMessage = $"GitHub API 返回 HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase})"
                };
            }

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            var obj = JObject.Parse(json);
            string tag = obj["tag_name"]?.Value<string>() ?? "";
            string cleanLatest = NormalizeVersionString(tag);
            string cleanCurrent = NormalizeVersionString(CurrentEnhancedVersion);

            string dlUrl = "";
            string assetName = "";
            long assetSize = 0;
            if (obj["assets"] is JArray assets) {
                var exeAsset = assets.FirstOrDefault(a => (a["name"]?.Value<string>() ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                               ?? assets.FirstOrDefault();
                if (exeAsset is not null) {
                    dlUrl = exeAsset["browser_download_url"]?.Value<string>() ?? "";
                    assetName = exeAsset["name"]?.Value<string>() ?? "Plain.Craft.Launcher.2.exe";
                    assetSize = exeAsset["size"]?.Value<long>() ?? 0;
                }
            }

            bool hasNew = CompareVersions(cleanLatest, cleanCurrent) > 0;
            return new ReleaseCheckResult {
                Success = true,
                HasUpdate = hasNew,
                CurrentVersion = CurrentEnhancedVersion,
                LatestVersion = string.IsNullOrEmpty(cleanLatest) ? tag : cleanLatest,
                LatestTag = tag,
                ReleaseTitle = obj["name"]?.Value<string>() ?? tag,
                ReleaseNotes = obj["body"]?.Value<string>() ?? "暂无详细更新说明。",
                HtmlUrl = obj["html_url"]?.Value<string>() ?? $"https://github.com/{RepoOwnerAndName}/releases",
                AssetDownloadUrl = dlUrl,
                AssetName = assetName,
                AssetSize = assetSize,
                PublishedAt = obj["published_at"]?.Value<string>() ?? ""
            };
        } catch (Exception ex) {
            return new ReleaseCheckResult {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    public static async Task<string> DownloadUpdateBinaryAsync(
        string downloadUrl,
        string tempDir,
        IProgress<string>? progress = null,
        CancellationToken ct = default) {

        Directory.CreateDirectory(tempDir);
        string destPath = Path.Combine(tempDir, $"PCL_Enhanced_Update_{DateTime.Now:yyyyMMddHHmmss}.exe");

        string[] candidateUrls = {
            downloadUrl,
            "https://ghfast.top/" + downloadUrl
        };

        Exception? lastErr = null;
        foreach (string url in candidateUrls) {
            try {
                progress?.Report($"正在连接下载源：{ (url.Contains("ghfast") ? "GitHub 加速镜像" : "GitHub 官方直连") }……");
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                long? total = resp.Content.Headers.ContentLength;

                using (var srcStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var dstStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true)) {
                    byte[] buffer = new byte[65536];
                    long readTotal = 0;
                    int read;
                    while ((read = await srcStream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0) {
                        await dstStream.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                        readTotal += read;
                        if (total.HasValue && total.Value > 0) {
                            double pct = readTotal * 100.0 / total.Value;
                            progress?.Report($"正在下载新版本：{pct:F1}%（{WorldAndScreenshotService.FormatBytes(readTotal)} / {WorldAndScreenshotService.FormatBytes(total.Value)}）");
                        } else {
                            progress?.Report($"正在下载新版本：{WorldAndScreenshotService.FormatBytes(readTotal)}");
                        }
                    }
                }

                // 校验 PE MZ 头与最小体积（防止下载到错误 HTML 页面）
                var fi = new FileInfo(destPath);
                if (fi.Length < 1024 * 1024) {
                    throw new InvalidDataException($"下载文件体积异常（{fi.Length} 字节）");
                }
                byte[] magic = new byte[2];
                using (var checkFs = File.OpenRead(destPath)) {
                    if (checkFs.Read(magic, 0, 2) < 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z') {
                        throw new InvalidDataException("下载文件不是有效的 Windows 可执行程序（PE 校验未通过）");
                    }
                }

                progress?.Report("新版本下载并校验通过，准备替换重启……");
                return destPath;
            } catch (OperationCanceledException) {
                TryDelete(destPath);
                throw;
            } catch (Exception ex) {
                lastErr = ex;
                TryDelete(destPath);
            }
        }

        throw new InvalidOperationException($"更新包下载失败：{lastErr?.Message ?? "未知网络错误"}", lastErr);
    }

    /// <summary>
    /// 启动刚下载的新版 EXE 执行 --update 自替换并退出当前进程。
    /// </summary>
    public static void LaunchSelfReplaceAndExit(string currentExePath, string downloadedNewExePath) {
        int pid = Process.GetCurrentProcess().Id;
        var psi = new ProcessStartInfo {
            FileName = downloadedNewExePath,
            Arguments = $"--update {pid} \"{currentExePath}\" \"{downloadedNewExePath}\" True",
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(currentExePath) ?? AppDomain.CurrentDomain.BaseDirectory
        };
        Process.Start(psi);
        Environment.Exit(0);
    }

    /// <summary>
    /// 被 --update 参数唤起的新进程执行覆盖旧 EXE 并重新拉起启动器。
    /// </summary>
    public static void ExecuteUpdateReplace(int oldPid, string oldExePath, string newExePath, bool triggerRestart) {
        try {
            using var oldProc = Process.GetProcessById(oldPid);
            oldProc.WaitForExit(15000);
        } catch { }

        for (int i = 0; i < 20; i++) {
            try {
                File.Copy(newExePath, oldExePath, overwrite: true);
                break;
            } catch {
                Thread.Sleep(300);
            }
        }

        if (triggerRestart && File.Exists(oldExePath)) {
            try {
                Process.Start(new ProcessStartInfo {
                    FileName = oldExePath,
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(oldExePath) ?? ""
                });
            } catch { }
        }
    }

    private static string NormalizeVersionString(string raw) {
        string s = (raw ?? "").Trim().TrimStart('v', 'V');
        int dash = s.IndexOf('-');
        if (dash > 0) s = s.Substring(0, dash);
        return s;
    }

    private static int CompareVersions(string a, string b) {
        if (Version.TryParse(PadVersion(a), out var va) && Version.TryParse(PadVersion(b), out var vb)) {
            return va.CompareTo(vb);
        }
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static string PadVersion(string v) {
        if (string.IsNullOrWhiteSpace(v)) return "0.0.0";
        var parts = v.Split('.').ToList();
        while (parts.Count < 3) parts.Add("0");
        return string.Join(".", parts.Take(4));
    }

    private static void TryDelete(string path) {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
