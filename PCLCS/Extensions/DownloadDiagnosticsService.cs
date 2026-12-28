using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace PCLCS;

/// <summary>
/// 下载源测速优选、下载失败原因诊断与 CurseForge 手动下载补全导入服务。
/// </summary>
public static class DownloadDiagnosticsService {

    public sealed class MirrorProbeResult {
        public string Name { get; set; } = "";
        public string Category { get; set; } = "";
        public string Url { get; set; } = "";
        public bool Available { get; set; }
        public long LatencyMs { get; set; }
        public string StatusText { get; set; } = "";
    }

    public sealed class ProbeSummary {
        public List<MirrorProbeResult> Results { get; set; } = new();
        /// <summary>推荐的 PCL 下载源索引：0=尽量镜像，1=优先官方慢切镜像，2=尽量官方。</summary>
        public int RecommendedSourceIndex { get; set; } = 1;
        public string RecommendationText { get; set; } = "";
    }

    public static async Task<ProbeSummary> ProbeMirrorsAsync(CancellationToken ct = default) {
        var targets = new[] {
            ("BMCLAPI 镜像", "mirror", "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json"),
            ("Mojang 官方源", "official", "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json"),
            ("Modrinth 官方 API", "mod", "https://api.modrinth.com/v2/tag/loader"),
            ("CurseForge CDN", "mod", "https://edge.forgecdn.net/")
        };

        var tasks = targets.Select(t => ProbeSingleAsync(t.Item1, t.Item2, t.Item3, ct)).ToArray();
        var results = (await Task.WhenAll(tasks).ConfigureAwait(false)).ToList();

        var bmcl = results.First(r => r.Category == "mirror");
        var mojang = results.First(r => r.Category == "official");

        int recIndex;
        string recText;
        if (!mojang.Available && bmcl.Available) {
            recIndex = 0;
            recText = $"官方源当前不可达，建议切换为「尽量使用镜像源」（BMCLAPI {bmcl.LatencyMs} ms）。";
        } else if (bmcl.Available && (!mojang.Available || bmcl.LatencyMs + 120 < mojang.LatencyMs)) {
            recIndex = 0;
            recText = $"BMCLAPI 镜像显著更快（{bmcl.LatencyMs} ms vs 官方 {mojang.LatencyMs} ms），建议「尽量使用镜像源」。";
        } else if (mojang.Available && mojang.LatencyMs < 400) {
            recIndex = 1;
            recText = $"官方源直连顺畅（{mojang.LatencyMs} ms），建议「优先使用官方源，缓慢时换用镜像源」。";
        } else {
            recIndex = 1;
            recText = "建议保持「优先使用官方源，缓慢时换用镜像源」以兼顾速度与最新资源。";
        }

        return new ProbeSummary {
            Results = results,
            RecommendedSourceIndex = recIndex,
            RecommendationText = recText
        };
    }

    private static async Task<MirrorProbeResult> ProbeSingleAsync(string name, string category, string url, CancellationToken ct) {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        var sw = Stopwatch.StartNew();
        try {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            req.Headers.UserAgent.ParseAdd("SHL-Enhanced/1.0");
            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            sw.Stop();
            bool ok = (int)resp.StatusCode < 500;
            return new MirrorProbeResult {
                Name = name,
                Category = category,
                Url = url,
                Available = ok,
                LatencyMs = sw.ElapsedMilliseconds,
                StatusText = ok ? $"可用 ({sw.ElapsedMilliseconds} ms, HTTP {(int)resp.StatusCode})" : $"异常 (HTTP {(int)resp.StatusCode})"
            };
        } catch (Exception ex) {
            sw.Stop();
            return new MirrorProbeResult {
                Name = name,
                Category = category,
                Url = url,
                Available = false,
                LatencyMs = sw.ElapsedMilliseconds,
                StatusText = $"失败：{DiagnoseFailureShort(ex)}"
            };
        }
    }

    /// <summary>
    /// 对下载异常进行可读的根因分类与排查建议。
    /// </summary>
    public static string DiagnoseFailure(Exception ex, string? url = null) {
        string shortReason = DiagnoseFailureShort(ex);
        string msg = ex.ToString();
        if (msg.Contains("403") || (url is not null && url.IndexOf("curseforge", StringComparison.OrdinalIgnoreCase) >= 0 && msg.Contains("Forbidden"))) {
            return "【403 禁止访问】目标资源（常见于 CurseForge 作者禁止第三方下载）拒绝了直接拉取。请使用浏览器手动下载后，通过「百宝箱 → 手动下载补全导入」一键移入当前实例。";
        }
        if (msg.Contains("429")) {
            return "【429 请求限流】当前下载线程过高或短时间内请求过多。建议在「设置 → 系统」适当调低最大下载线程数后重试。";
        }
        if (msg.Contains("SHA") || msg.Contains("MD5") || msg.Contains("校验")) {
            return "【文件哈希校验失败】镜像节点返回了不完整或被劫持的文件，建议切换下载源或清理下载缓存后重试。";
        }
        return $"【{shortReason}】请检查本地代理/DNS 设置，或在「百宝箱 → 下载源测速优选」中切换到可用节点。";
    }

    private static string DiagnoseFailureShort(Exception ex) {
        if (ex is TaskCanceledException || ex is TimeoutException) return "连接超时";
        if (ex.InnerException is SocketException se) {
            return se.SocketErrorCode == SocketError.HostNotFound ? "DNS 解析失败" : $"网络错误 ({se.SocketErrorCode})";
        }
        if (ex.Message.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0 || ex.Message.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0) {
            return "TLS/证书握手失败";
        }
        return ex.Message;
    }

    /// <summary>
    /// 校验并导入用户手动通过浏览器下载的 Mod (.jar) 或资源包 (.zip) 到目标实例目录。
    /// </summary>
    public static (int Imported, List<string> Skipped) ImportManualFiles(IEnumerable<string> filePaths, string targetModsDir) {
        Directory.CreateDirectory(targetModsDir);
        int imported = 0;
        var skipped = new List<string>();
        foreach (string src in filePaths) {
            if (!File.Exists(src)) continue;
            string name = Path.GetFileName(src);
            string ext = Path.GetExtension(src);
            if (!ext.Equals(".jar", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) {
                skipped.Add($"{name}（非 .jar/.zip 文件）");
                continue;
            }
            try {
                // 校验是否为完整有效的压缩包，防止导入未下载完的损坏文件
                using (var z = ZipFile.OpenRead(src)) {
                    _ = z.Entries.Count;
                }
                string dest = Path.Combine(targetModsDir, name);
                File.Copy(src, dest, overwrite: true);
                imported++;
            } catch (Exception ex) {
                skipped.Add($"{name}（文件损坏或未下载完：{ex.Message}）");
            }
        }
        return (imported, skipped);
    }

    /// <summary>
    /// 查找系统「下载」目录中最近 30 分钟内手动下载的 .jar 文件，方便 CurseForge 手动兜底一键导入。
    /// </summary>
    public static List<string> FindRecentDownloadedJars(int withinMinutes = 30) {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return new List<string>();
        DateTime cutoff = DateTime.Now.AddMinutes(-withinMinutes);
        return Directory.EnumerateFiles(downloads, "*.jar", SearchOption.TopDirectoryOnly)
            .Where(f => File.GetLastWriteTime(f) >= cutoff)
            .OrderByDescending(File.GetLastWriteTime)
            .ToList();
    }
}
