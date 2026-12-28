using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 实例配置与模组状态轻量快照回滚（不拷贝大型存档）以及模组清单导出服务。
/// </summary>
public static class InstanceSnapshotService {

    public sealed class SnapshotInfo {
        public string ZipPath { get; set; } = "";
        public string FileName { get; set; } = "";
        public string Note { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public long SizeBytes { get; set; }
        public int ModCount { get; set; }
        public string DisplayTitle =>
            $"{CreatedAt:yyyy-MM-dd HH:mm:ss}  |  {(string.IsNullOrWhiteSpace(Note) ? "常规配置快照" : Note)}";
        public string DisplaySubtitle =>
            $"体积：{WorldAndScreenshotService.FormatBytes(SizeBytes)}  ·  记录模组：{ModCount} 个  ·  {FileName}";
    }

    public sealed class ModManifestItem {
        public string BaseJarName { get; set; } = "";
        public bool Enabled { get; set; }
        public long SizeBytes { get; set; }
    }

    public static string GetSnapshotFolder(string instanceIndieDir) =>
        Path.Combine(instanceIndieDir, "PCL", "Snapshots");

    public static List<SnapshotInfo> ListSnapshots(string instanceIndieDir) {
        var list = new List<SnapshotInfo>();
        string dir = GetSnapshotFolder(instanceIndieDir);
        if (!Directory.Exists(dir)) return list;

        foreach (string zipPath in Directory.EnumerateFiles(dir, "*.zip").OrderByDescending(File.GetCreationTimeUtc)) {
            try {
                var fi = new FileInfo(zipPath);
                string note = "";
                int modCount = 0;
                DateTime created = fi.LastWriteTime;

                using (var archive = ZipFile.OpenRead(zipPath)) {
                    var metaEntry = archive.GetEntry("snapshot_meta.json");
                    if (metaEntry is not null) {
                        using var sr = new StreamReader(metaEntry.Open(), Encoding.UTF8);
                        var obj = JObject.Parse(sr.ReadToEnd());
                        note = obj["note"]?.Value<string>() ?? "";
                        modCount = obj["modCount"]?.Value<int>() ?? 0;
                        if (DateTime.TryParse(obj["createdAt"]?.Value<string>(), out var dt)) created = dt;
                    }
                }

                list.Add(new SnapshotInfo {
                    ZipPath = zipPath,
                    FileName = fi.Name,
                    Note = note,
                    CreatedAt = created,
                    SizeBytes = fi.Length,
                    ModCount = modCount
                });
            } catch { }
        }
        return list;
    }

    /// <summary>
    /// 创建轻量快照：备份 config/、defaultconfigs/、kubejs/、options*.txt、servers.dat 以及 mods 启用/禁用状态清单。
    /// </summary>
    /// <summary>
    /// 启动前静默创建滚动轻量快照（10 分钟内不重复创建，最多保留最近 maxKeep 份自动快照）。
    /// </summary>
    public static void TryCreateRollingAutoSnapshot(string instanceIndieDir, int maxKeep = 3) {
        try {
            if (string.IsNullOrWhiteSpace(instanceIndieDir) || !Directory.Exists(instanceIndieDir)) return;
            string snapDir = GetSnapshotFolder(instanceIndieDir);
            if (Directory.Exists(snapDir)) {
                var existingAuto = Directory.EnumerateFiles(snapDir, "*自动启动前备份*.zip")
                    .Select(f => new FileInfo(f))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .ToList();
                if (existingAuto.Count > 0 && (DateTime.UtcNow - existingAuto[0].LastWriteTimeUtc).TotalMinutes < 10) {
                    return;
                }
                foreach (var old in existingAuto.Skip(Math.Max(1, maxKeep) - 1)) {
                    try { old.Delete(); } catch { }
                }
            }
            CreateSnapshot(instanceIndieDir, "自动启动前备份");
        } catch { }
    }

    public static SnapshotInfo CreateSnapshot(string instanceIndieDir, string note = "") {
        string snapDir = GetSnapshotFolder(instanceIndieDir);
        Directory.CreateDirectory(snapDir);

        string safeNote = Regex.Replace((note ?? "").Trim(), @"[\\/:*?""<>|]", "_");
        if (safeNote.Length > 32) safeNote = safeNote.Substring(0, 32);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string zipName = string.IsNullOrWhiteSpace(safeNote) ? $"Snapshot_{stamp}.zip" : $"Snapshot_{stamp}_{safeNote}.zip";
        string zipPath = Path.Combine(snapDir, zipName);

        var modManifest = CaptureModManifest(instanceIndieDir);
        var metaObj = new JObject {
            ["note"] = string.IsNullOrWhiteSpace(note) ? "手动快照" : note.Trim(),
            ["createdAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ["modCount"] = modManifest.Count,
            ["mods"] = JArray.FromObject(modManifest)
        };

        using (var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create)) {
            // 写入元数据与模组状态清单
            var metaEntry = archive.CreateEntry("snapshot_meta.json", CompressionLevel.Optimal);
            using (var sw = new StreamWriter(metaEntry.Open(), new UTF8Encoding(false))) {
                sw.Write(metaObj.ToString(Formatting.Indented));
            }

            // 备份单文件配置
            string[] rootFiles = { "options.txt", "optionsof.txt", "optionsshaders.txt", "servers.dat", "hotbar.nbt" };
            foreach (string rf in rootFiles) {
                string full = Path.Combine(instanceIndieDir, rf);
                if (File.Exists(full)) {
                    archive.CreateEntryFromFile(full, "files/" + rf, CompressionLevel.Optimal);
                }
            }

            // 备份轻量配置目录（跳过体积过大的缓存文件）
            string[] configDirs = { "config", "defaultconfigs", "kubejs" };
            foreach (string cd in configDirs) {
                string fullDir = Path.Combine(instanceIndieDir, cd);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string file in Directory.EnumerateFiles(fullDir, "*", SearchOption.AllDirectories)) {
                    try {
                        var fi = new FileInfo(file);
                        if (fi.Length > 25 * 1024 * 1024) continue; // 跳过超过 25MB 的二进制缓存
                        string rel = file.Substring(instanceIndieDir.TrimEnd('\\', '/').Length + 1).Replace('\\', '/');
                        archive.CreateEntryFromFile(file, "files/" + rel, CompressionLevel.Optimal);
                    } catch { }
                }
            }
        }

        var outFi = new FileInfo(zipPath);
        return new SnapshotInfo {
            ZipPath = zipPath,
            FileName = outFi.Name,
            Note = string.IsNullOrWhiteSpace(note) ? "手动快照" : note.Trim(),
            CreatedAt = DateTime.Now,
            SizeBytes = outFi.Length,
            ModCount = modManifest.Count
        };
    }

    /// <summary>
    /// 一键回滚到指定快照：还原配置文件，并按快照恢复模组的启用/禁用状态（快照之后新增的模组自动转为 .disabled）。
    /// </summary>
    public static string RestoreSnapshot(string instanceIndieDir, string snapshotZipPath, bool disableNewlyAddedMods = true) {
        if (!File.Exists(snapshotZipPath)) throw new FileNotFoundException("找不到快照文件", snapshotZipPath);

        int restoredFiles = 0;
        int toggledMods = 0;
        List<ModManifestItem>? savedMods = null;

        using (var archive = ZipFile.OpenRead(snapshotZipPath)) {
            var metaEntry = archive.GetEntry("snapshot_meta.json");
            if (metaEntry is not null) {
                using var sr = new StreamReader(metaEntry.Open(), Encoding.UTF8);
                var obj = JObject.Parse(sr.ReadToEnd());
                savedMods = obj["mods"]?.ToObject<List<ModManifestItem>>();
            }

            foreach (var entry in archive.Entries) {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string fullName = entry.FullName.Replace('\\', '/');
                if (!fullName.StartsWith("files/", StringComparison.OrdinalIgnoreCase)) continue;

                string rel = fullName.Substring("files/".Length);
                string destPath = Path.GetFullPath(Path.Combine(instanceIndieDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                string rootFull = Path.GetFullPath(instanceIndieDir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar);
                if (!destPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                entry.ExtractToFile(destPath, overwrite: true);
                restoredFiles++;
            }
        }

        // 按快照同步 mods 目录启用/禁用状态
        string modsDir = Path.Combine(instanceIndieDir, "mods");
        if (savedMods is not null && Directory.Exists(modsDir)) {
            var map = savedMods.ToDictionary(m => m.BaseJarName, m => m.Enabled, StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.EnumerateFiles(modsDir).ToList()) {
                bool isEnabledNow = file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
                bool isDisabledNow = file.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase);
                if (!isEnabledNow && !isDisabledNow) continue;

                string baseJar = isDisabledNow
                    ? Path.GetFileName(file.Substring(0, file.Length - ".disabled".Length))
                    : Path.GetFileName(file);

                if (map.TryGetValue(baseJar, out bool shouldEnable)) {
                    if (shouldEnable && isDisabledNow) {
                        string target = Path.Combine(modsDir, baseJar);
                        if (!File.Exists(target)) { File.Move(file, target); toggledMods++; }
                    } else if (!shouldEnable && isEnabledNow) {
                        string target = Path.Combine(modsDir, baseJar + ".disabled");
                        if (!File.Exists(target)) { File.Move(file, target); toggledMods++; }
                    }
                } else if (disableNewlyAddedMods && isEnabledNow) {
                    string target = Path.Combine(modsDir, baseJar + ".disabled");
                    if (!File.Exists(target)) { File.Move(file, target); toggledMods++; }
                }
            }
        }

        return $"快照回滚成功：已还原 {restoredFiles} 个配置文件，同步调整 {toggledMods} 个模组的启用/禁用状态。";
    }

    /// <summary>
    /// 导出当前实例的模组清单（支持 Markdown 表格或纯文本列表）。
    /// </summary>
    public static string BuildModListExportText(string instanceName, IEnumerable<ModDependencyChecker.ModMeta> mods, bool asMarkdown = true) {
        var list = mods.OrderByDescending(m => m.Enabled).ThenBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        var sb = new StringBuilder();
        if (asMarkdown) {
            sb.AppendLine($"# {instanceName} 模组清单（共 {list.Count} 个，启用 {list.Count(m => m.Enabled)} 个）");
            sb.AppendLine();
            sb.AppendLine("| 状态 | 模组名称 | Mod ID | 版本 | 加载器 | 文件名 |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (var m in list) {
                string st = m.Enabled ? "启用" : "禁用";
                sb.AppendLine($"| {st} | {EscapeMd(m.DisplayName)} | `{EscapeMd(m.ModId)}` | {EscapeMd(m.Version)} | {m.Loader} | `{EscapeMd(m.FileName)}` |");
            }
        } else {
            sb.AppendLine($"{instanceName} 模组清单（生成时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}，共 {list.Count} 个）");
            sb.AppendLine(new string('=', 60));
            foreach (var m in list) {
                sb.AppendLine($"[{(m.Enabled ? "启用" : "禁用")}] {m.DisplayName} ({m.ModId} {m.Version}) - {m.FileName}");
            }
        }
        return sb.ToString();
    }

    private static string EscapeMd(string s) =>
        (s ?? "").Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");

    private static List<ModManifestItem> CaptureModManifest(string instanceIndieDir) {
        var items = new List<ModManifestItem>();
        string modsDir = Path.Combine(instanceIndieDir, "mods");
        if (!Directory.Exists(modsDir)) return items;

        foreach (string f in Directory.EnumerateFiles(modsDir)) {
            bool en = f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
            bool dis = f.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase);
            if (!en && !dis) continue;
            string baseJar = dis
                ? Path.GetFileName(f.Substring(0, f.Length - ".disabled".Length))
                : Path.GetFileName(f);
            items.Add(new ModManifestItem {
                BaseJarName = baseJar,
                Enabled = en,
                SizeBytes = new FileInfo(f).Length
            });
        }
        return items.OrderBy(i => i.BaseJarName, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
