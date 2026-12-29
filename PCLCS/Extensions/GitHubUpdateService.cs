using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 免 API 速率限制（无 60 次/小时 403 限制）的 SHL 自动检查更新与平滑自替换重启服务：
/// 优先通过 GitHub Web Atom Feed (releases.atom) 与镜像通道获取最新版本，彻底规避 api.github.com 403 Rate Limit。
/// </summary>
public static class GitHubUpdateService {

    public const string CurrentEnhancedVersion = "1.0.3";
    public const string RepoOwnerAndName = "STARSHINE56/SHL";
    public const string PrimaryAssetFileName = "SHL.exe";
    public const string FallbackAssetFileName = "STARSHINE.Launcher.exe";
    public const string LegacyAssetFileName = "Plain.Craft.Launcher.2.exe";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient() {
        var handler = new HttpClientHandler {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) SHL/1.0.3");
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
        public string AssetName { get; set; } = PrimaryAssetFileName;
        public long AssetSize { get; set; }
        public string PublishedAt { get; set; } = "";
    }

    public static async Task<ReleaseCheckResult> CheckLatestReleaseAsync(CancellationToken ct = default) {
        var errors = new List<string>();

        // 通道 1 & 2：通过 GitHub Web Atom Feed 获取（不走 api.github.com，彻底无 60 次/小时 403 限流）
        string[] atomUrls = {
            $"https://github.com/{RepoOwnerAndName}/releases.atom",
            $"https://ghfast.top/https://github.com/{RepoOwnerAndName}/releases.atom"
        };
        foreach (string atomUrl in atomUrls) {
            try {
                using var resp = await Http.GetAsync(atomUrl, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) {
                    errors.Add($"Atom ({(int)resp.StatusCode})");
                    continue;
                }
                string xml = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                var parsed = TryParseAtomFeed(xml);
                if (parsed is not null) return parsed;
            } catch (Exception ex) {
                errors.Add(ex.Message);
            }
        }

        // 通道 3：通过 releases/latest 302 重定向 URL 提取最新 tag（同样不消耗 API 配额）
        string[] latestWebUrls = {
            $"https://github.com/{RepoOwnerAndName}/releases/latest",
            $"https://ghfast.top/https://github.com/{RepoOwnerAndName}/releases/latest"
        };
        foreach (string webUrl in latestWebUrls) {
            try {
                using var req = new HttpRequestMessage(HttpMethod.Get, webUrl);
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                string finalUri = resp.RequestMessage?.RequestUri?.ToString() ?? "";
                var m = Regex.Match(finalUri, @"/releases/tag/([^/?#]+)", RegexOptions.IgnoreCase);
                if (m.Success) {
                    string tag = Uri.UnescapeDataString(m.Groups[1].Value);
                    return BuildResultFromTag(tag, $"SHL {tag}", "已通过免限流通道检测到版本信息。", "");
                }
            } catch (Exception ex) {
                errors.Add(ex.Message);
            }
        }

        // 通道 4：兜底尝试 GitHub REST API
        try {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{RepoOwnerAndName}/releases/latest");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode) {
                var obj = JObject.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                string tag = obj["tag_name"]?.Value<string>() ?? "";
                if (!string.IsNullOrEmpty(tag)) {
                    var res = BuildResultFromTag(
                        tag,
                        obj["name"]?.Value<string>() ?? tag,
                        obj["body"]?.Value<string>() ?? "",
                        obj["published_at"]?.Value<string>() ?? "");
                    if (obj["assets"] is JArray assets) {
                        var exeAsset = assets.FirstOrDefault(a => (a["name"]?.Value<string>() ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                        if (exeAsset is not null) {
                            res.AssetDownloadUrl = exeAsset["browser_download_url"]?.Value<string>() ?? res.AssetDownloadUrl;
                            res.AssetName = exeAsset["name"]?.Value<string>() ?? res.AssetName;
                            res.AssetSize = exeAsset["size"]?.Value<long>() ?? 0;
                        }
                    }
                    return res;
                }
            }
        } catch (Exception ex) {
            errors.Add(ex.Message);
        }

        return new ReleaseCheckResult {
            Success = false,
            ErrorMessage = "多通道检查均未响应（" + string.Join(" / ", errors.Distinct().Take(3)) + "）"
        };
    }

    private static ReleaseCheckResult? TryParseAtomFeed(string xml) {
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://www.w3.org/2005/Atom";
        var entry = doc.Root?.Element(ns + "entry");
        if (entry is null) return null;

        string title = entry.Element(ns + "title")?.Value?.Trim() ?? "";
        string updated = entry.Element(ns + "updated")?.Value?.Trim() ?? "";
        string href = entry.Element(ns + "link")?.Attribute("href")?.Value ?? "";
        string idVal = entry.Element(ns + "id")?.Value ?? "";
        string htmlContent = entry.Element(ns + "content")?.Value ?? "";

        string tag = "";
        var m = Regex.Match(href, @"/releases/tag/([^/?#]+)", RegexOptions.IgnoreCase);
        if (m.Success) {
            tag = Uri.UnescapeDataString(m.Groups[1].Value);
        } else {
            var m2 = Regex.Match(idVal, @"/([^/]+)$");
            if (m2.Success) tag = Uri.UnescapeDataString(m2.Groups[1].Value);
        }
        if (string.IsNullOrWhiteSpace(tag)) return null;

        string plainNotes = HtmlToReadableText(htmlContent);
        return BuildResultFromTag(tag, string.IsNullOrWhiteSpace(title) ? tag : title, plainNotes, updated, href);
    }

    private static ReleaseCheckResult BuildResultFromTag(string tag, string title, string notes, string publishedAt, string? htmlUrl = null) {
        string cleanLatest = NormalizeVersionString(tag);
        string cleanCurrent = NormalizeVersionString(CurrentEnhancedVersion);
        bool hasNew = CompareVersions(cleanLatest, cleanCurrent) > 0;

        return new ReleaseCheckResult {
            Success = true,
            HasUpdate = hasNew,
            CurrentVersion = CurrentEnhancedVersion,
            LatestVersion = string.IsNullOrEmpty(cleanLatest) ? tag : cleanLatest,
            LatestTag = tag,
            ReleaseTitle = title,
            ReleaseNotes = string.IsNullOrWhiteSpace(notes) ? "暂无详细更新日志。" : notes,
            HtmlUrl = string.IsNullOrWhiteSpace(htmlUrl) ? $"https://github.com/{RepoOwnerAndName}/releases/tag/{tag}" : htmlUrl!,
            AssetDownloadUrl = $"https://github.com/{RepoOwnerAndName}/releases/download/{tag}/{PrimaryAssetFileName}",
            AssetName = PrimaryAssetFileName,
            PublishedAt = publishedAt
        };
    }

    private static string HtmlToReadableText(string html) {
        if (string.IsNullOrWhiteSpace(html)) return "";
        string s = html;
        s = Regex.Replace(s, @"<li[^>]*>", "• ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</(p|div|h1|h2|h3|h4|li|tr)>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>]+>", "");
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }

    public static async Task<string> DownloadUpdateBinaryAsync(
        string downloadUrlOrTag,
        string tempDir,
        IProgress<string>? progress = null,
        CancellationToken ct = default) {

        Directory.CreateDirectory(tempDir);
        string destPath = Path.Combine(tempDir, $"SHL_Update_{DateTime.Now:yyyyMMddHHmmss}.exe");

        var candidateUrls = new List<string>();
        var tagMatch = Regex.Match(downloadUrlOrTag, @"/releases/download/([^/]+)/", RegexOptions.IgnoreCase);
        if (tagMatch.Success) {
            string tag = tagMatch.Groups[1].Value;
            string primary = $"https://github.com/{RepoOwnerAndName}/releases/download/{tag}/{PrimaryAssetFileName}";
            string fallback = $"https://github.com/{RepoOwnerAndName}/releases/download/{tag}/{FallbackAssetFileName}";
            string legacy = $"https://github.com/{RepoOwnerAndName}/releases/download/{tag}/{LegacyAssetFileName}";
            candidateUrls.Add("https://ghfast.top/" + primary);
            candidateUrls.Add(primary);
            candidateUrls.Add("https://ghfast.top/" + fallback);
            candidateUrls.Add(fallback);
            candidateUrls.Add("https://ghfast.top/" + legacy);
            candidateUrls.Add(legacy);
        } else {
            candidateUrls.Add("https://ghfast.top/" + downloadUrlOrTag);
            candidateUrls.Add(downloadUrlOrTag);
        }

        using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        dlClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) SHL/1.0.3");

        Exception? lastErr = null;
        foreach (string url in candidateUrls.Distinct(StringComparer.OrdinalIgnoreCase)) {
            try {
                progress?.Report($"正在连接更新源：{ (url.Contains("ghfast") ? "高速镜像通道" : "GitHub 官方通道") }……");
                using var resp = await dlClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) {
                    lastErr = new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                    continue;
                }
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
                            progress?.Report($"正在下载 SHL 新版本：{pct:F1}%（{WorldAndScreenshotService.FormatBytes(readTotal)} / {WorldAndScreenshotService.FormatBytes(total.Value)}）");
                        } else {
                            progress?.Report($"正在下载 SHL 新版本：{WorldAndScreenshotService.FormatBytes(readTotal)}");
                        }
                    }
                }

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

                progress?.Report("新版本校验通过，正在自动替换并重启 SHL……");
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

    public static void ExecuteUpdateReplace(int oldPid, string oldExePath, string newExePath, bool triggerRestart) {
        try {
            using var oldProc = Process.GetProcessById(oldPid);
            oldProc.WaitForExit(15000);
        } catch { }

        string targetExePath = oldExePath;
        string? oldDir = Path.GetDirectoryName(oldExePath);
        string oldBaseName = Path.GetFileNameWithoutExtension(oldExePath);
        bool isLegacyExeName =
            oldBaseName.IndexOf("Plain Craft", StringComparison.OrdinalIgnoreCase) >= 0 ||
            oldBaseName.IndexOf("Plain.Craft", StringComparison.OrdinalIgnoreCase) >= 0 ||
            oldBaseName.IndexOf("STARSHINE", StringComparison.OrdinalIgnoreCase) >= 0 ||
            oldBaseName.Equals("PCL", StringComparison.OrdinalIgnoreCase) ||
            oldBaseName.Equals("PCL2", StringComparison.OrdinalIgnoreCase);

        if (isLegacyExeName && !string.IsNullOrEmpty(oldDir)) {
            targetExePath = Path.Combine(oldDir, "SHL.exe");
        }

        bool copied = false;
        for (int i = 0; i < 20; i++) {
            try {
                File.Copy(newExePath, targetExePath, overwrite: true);
                copied = true;
                break;
            } catch {
                Thread.Sleep(300);
            }
        }
        if (!copied) {
            targetExePath = oldExePath;
            for (int i = 0; i < 10; i++) {
                try {
                    File.Copy(newExePath, targetExePath, overwrite: true);
                    break;
                } catch {
                    Thread.Sleep(300);
                }
            }
        } else if (!string.Equals(targetExePath, oldExePath, StringComparison.OrdinalIgnoreCase)) {
            TryDelete(oldExePath);
        }

        ShellIconRefreshService.RefreshShellAndDesktopIcons(
            targetExePath,
            forceIe4uinit: true,
            migratedFromExePath: string.Equals(targetExePath, oldExePath, StringComparison.OrdinalIgnoreCase) ? null : oldExePath);

        if (triggerRestart && File.Exists(targetExePath)) {
            try {
                Process.Start(new ProcessStartInfo {
                    FileName = targetExePath,
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(targetExePath) ?? ""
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
