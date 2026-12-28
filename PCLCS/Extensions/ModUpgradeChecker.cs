using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 跨版本升级前的 Mod 兼容性预检与一键升级/禁用服务（基于 Modrinth SHA1 批量查询）。
/// </summary>
public static class ModUpgradeChecker {

    private static readonly HttpClient SharedHttp = new() {
        Timeout = TimeSpan.FromSeconds(45)
    };

    public enum ModCompatStatus {
        Upgradable,
        UpToDate,
        Incompatible,
        Unknown
    }

    public sealed class ModCheckItem {
        public string FileName { get; set; } = "";
        public string FullPath { get; set; } = "";
        public string Sha1 { get; set; } = "";
        public string ProjectId { get; set; } = "";
        public string CurrentVersionNumber { get; set; } = "";
        public string TargetVersionNumber { get; set; } = "";
        public string TargetFileName { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public ModCompatStatus Status { get; set; } = ModCompatStatus.Unknown;

        public string StatusText => Status switch {
            ModCompatStatus.Upgradable => $"可升级 → {TargetVersionNumber}",
            ModCompatStatus.UpToDate => "已兼容最新",
            ModCompatStatus.Incompatible => "暂无目标版本（建议禁用）",
            _ => "未识别（非 Modrinth 或本地 Mod）"
        };
    }

    public sealed class ModUpgradeReport {
        public string TargetMcVersion { get; set; } = "";
        public string TargetLoader { get; set; } = "";
        public List<ModCheckItem> Items { get; set; } = new();
        public int UpgradableCount => Items.Count(i => i.Status == ModCompatStatus.Upgradable);
        public int UpToDateCount => Items.Count(i => i.Status == ModCompatStatus.UpToDate);
        public int IncompatibleCount => Items.Count(i => i.Status == ModCompatStatus.Incompatible);
        public int UnknownCount => Items.Count(i => i.Status == ModCompatStatus.Unknown);
    }

    /// <summary>
    /// 扫描实例 mods 目录并向 Modrinth 批量查询目标 MC 版本与加载器的兼容状态。
    /// </summary>
    public static async Task<ModUpgradeReport> CheckModsAsync(
        string instanceIndiePath,
        string targetMcVersion,
        string targetLoader,
        IProgress<string>? progress = null,
        CancellationToken ct = default) {

        string loaderKey = NormalizeLoader(targetLoader);
        var report = new ModUpgradeReport {
            TargetMcVersion = targetMcVersion.Trim(),
            TargetLoader = loaderKey
        };

        string modsDir = Path.Combine(instanceIndiePath, "mods");
        if (!Directory.Exists(modsDir)) return report;

        var jarFiles = Directory.EnumerateFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly).ToList();
        if (jarFiles.Count == 0) return report;

        progress?.Report($"正在计算 {jarFiles.Count} 个 Mod 的 SHA1 哈希...");
        var items = new List<ModCheckItem>();
        foreach (string jar in jarFiles) {
            ct.ThrowIfCancellationRequested();
            items.Add(new ModCheckItem {
                FileName = Path.GetFileName(jar),
                FullPath = jar,
                Sha1 = ComputeSha1(jar)
            });
        }

        // 1. 识别已知 Modrinth 项目
        progress?.Report("正在向 Modrinth 识别已安装的 Mod...");
        var recognized = await PostJsonAsync(
            "https://api.modrinth.com/v2/version_files",
            new { hashes = items.Select(i => i.Sha1).ToArray(), algorithm = "sha1" },
            ct).ConfigureAwait(false);

        var recognizedHashes = new List<string>();
        if (recognized is not null) {
            foreach (var item in items) {
                if (recognized[item.Sha1] is JObject verObj) {
                    item.ProjectId = verObj["project_id"]?.Value<string>() ?? "";
                    item.CurrentVersionNumber = verObj["version_number"]?.Value<string>() ?? "";
                    recognizedHashes.Add(item.Sha1);
                }
            }
        }

        // 2. 查询目标版本 + 加载器的最新兼容版本
        if (recognizedHashes.Count > 0) {
            progress?.Report($"正在检查 {recognizedHashes.Count} 个 Mod 对 {targetMcVersion} ({loaderKey}) 的兼容性...");
            var updates = await PostJsonAsync(
                "https://api.modrinth.com/v2/version_files/update",
                new {
                    hashes = recognizedHashes.ToArray(),
                    algorithm = "sha1",
                    loaders = string.IsNullOrEmpty(loaderKey) ? Array.Empty<string>() : new[] { loaderKey },
                    game_versions = string.IsNullOrEmpty(targetMcVersion) ? Array.Empty<string>() : new[] { targetMcVersion.Trim() }
                },
                ct).ConfigureAwait(false);

            foreach (var item in items.Where(i => !string.IsNullOrEmpty(i.ProjectId))) {
                if (updates?[item.Sha1] is JObject targetVer) {
                    var primaryFile = (targetVer["files"] as JArray)?.FirstOrDefault(f => f["primary"]?.Value<bool>() == true)
                                      ?? (targetVer["files"] as JArray)?.FirstOrDefault();
                    string newSha1 = primaryFile?["hashes"]?["sha1"]?.Value<string>() ?? "";
                    string dlUrl = primaryFile?["url"]?.Value<string>() ?? "";
                    string newName = primaryFile?["filename"]?.Value<string>() ?? item.FileName;
                    string newVerNum = targetVer["version_number"]?.Value<string>() ?? "";

                    if (string.Equals(newSha1, item.Sha1, StringComparison.OrdinalIgnoreCase)) {
                        item.Status = ModCompatStatus.UpToDate;
                        item.TargetVersionNumber = newVerNum;
                    } else if (!string.IsNullOrEmpty(dlUrl)) {
                        item.Status = ModCompatStatus.Upgradable;
                        item.TargetVersionNumber = newVerNum;
                        item.TargetFileName = newName;
                        item.DownloadUrl = dlUrl;
                    } else {
                        item.Status = ModCompatStatus.Incompatible;
                    }
                } else {
                    item.Status = ModCompatStatus.Incompatible;
                }
            }
        }

        report.Items = items
            .OrderBy(i => i.Status)
            .ThenBy(i => i.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return report;
    }

    /// <summary>
    /// 执行升级计划：下载可升级 Mod 并替换旧版，将不兼容 Mod 重命名为 .disabled。
    /// </summary>
    public static async Task<(int Upgraded, int Disabled, List<string> Errors)> ApplyUpgradePlanAsync(
        ModUpgradeReport report,
        bool downloadUpgrades,
        bool disableIncompatible,
        IProgress<string>? progress = null,
        CancellationToken ct = default) {

        int upgraded = 0;
        int disabled = 0;
        var errors = new List<string>();

        if (downloadUpgrades) {
            var toUpgrade = report.Items.Where(i => i.Status == ModCompatStatus.Upgradable && !string.IsNullOrEmpty(i.DownloadUrl)).ToList();
            for (int idx = 0; idx < toUpgrade.Count; idx++) {
                ct.ThrowIfCancellationRequested();
                var item = toUpgrade[idx];
                progress?.Report($"正在升级 ({idx + 1}/{toUpgrade.Count})：{item.TargetFileName}");
                try {
                    string modsDir = Path.GetDirectoryName(item.FullPath) ?? "";
                    string destPath = Path.Combine(modsDir, item.TargetFileName);
                    string tmpPath = destPath + ".pcltmp";

                    using var req = new HttpRequestMessage(HttpMethod.Get, item.DownloadUrl);
                    req.Headers.UserAgent.ParseAdd("SHL-Enhanced/1.0");
                    using var resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false);
                    resp.EnsureSuccessStatusCode();
                    byte[] bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    File.WriteAllBytes(tmpPath, bytes);

                    if (File.Exists(item.FullPath) && !string.Equals(item.FullPath, destPath, StringComparison.OrdinalIgnoreCase)) {
                        File.Delete(item.FullPath);
                    }
                    if (File.Exists(destPath)) File.Delete(destPath);
                    File.Move(tmpPath, destPath);
                    upgraded++;
                } catch (Exception ex) {
                    errors.Add($"{item.FileName} 升级失败：{ex.Message}");
                }
            }
        }

        if (disableIncompatible) {
            foreach (var item in report.Items.Where(i => i.Status == ModCompatStatus.Incompatible)) {
                ct.ThrowIfCancellationRequested();
                try {
                    if (File.Exists(item.FullPath)) {
                        string disabledPath = item.FullPath + ".disabled";
                        if (File.Exists(disabledPath)) File.Delete(disabledPath);
                        File.Move(item.FullPath, disabledPath);
                        disabled++;
                    }
                } catch (Exception ex) {
                    errors.Add($"{item.FileName} 禁用失败：{ex.Message}");
                }
            }
        }

        return (upgraded, disabled, errors);
    }

    private static async Task<JObject?> PostJsonAsync(string url, object bodyObj, CancellationToken ct) {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) {
            Content = new StringContent(JsonConvert.SerializeObject(bodyObj), Encoding.UTF8, "application/json")
        };
        req.Headers.UserAgent.ParseAdd("SHL-Enhanced/1.0 (https://github.com/STARSHINE56/SHL)");
        using var resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;
        string raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        return JObject.Parse(raw);
    }

    private static string NormalizeLoader(string loader) {
        string s = (loader ?? "").Trim().ToLowerInvariant();
        if (s.Contains("neoforge")) return "neoforge";
        if (s.Contains("fabric")) return "fabric";
        if (s.Contains("quilt")) return "quilt";
        if (s.Contains("forge")) return "forge";
        return s;
    }

    private static string ComputeSha1(string filePath) {
        using var sha1 = SHA1.Create();
        using var fs = File.OpenRead(filePath);
        byte[] hash = sha1.ComputeHash(fs);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
}
