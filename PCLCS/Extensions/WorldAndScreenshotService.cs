using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace PCLCS;

/// <summary>
/// 实例存档（含 level.dat 解析、备份/恢复、数据包开关）与截图管理服务。
/// </summary>
public static class WorldAndScreenshotService {

    public sealed class WorldInfo {
        public string FolderName { get; set; } = "";
        public string FullPath { get; set; } = "";
        public string WorldName { get; set; } = "";
        public string GameMode { get; set; } = "未知";
        public string VersionName { get; set; } = "";
        public string SeedText { get; set; } = "";
        public DateTime LastPlayed { get; set; }
        public long SizeBytes { get; set; }
        public int DataPackCount { get; set; }
        public string IconPath { get; set; } = "";
        public string SizeDisplay => FormatBytes(SizeBytes);
    }

    public sealed class DataPackInfo {
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public bool IsEnabled { get; set; }
        public bool IsDirectory { get; set; }
        public string StatusDisplay => IsEnabled ? "已启用" : "已禁用";
    }

    public sealed class ScreenshotInfo {
        public string FileName { get; set; } = "";
        public string FullPath { get; set; } = "";
        public DateTime CreatedTime { get; set; }
        public long SizeBytes { get; set; }
        public string SizeDisplay => FormatBytes(SizeBytes);
    }

    public static List<WorldInfo> ScanWorlds(string instanceIndiePath) {
        var list = new List<WorldInfo>();
        string savesDir = Path.Combine(instanceIndiePath, "saves");
        if (!Directory.Exists(savesDir)) return list;

        foreach (string dir in Directory.EnumerateDirectories(savesDir)) {
            string folderName = Path.GetFileName(dir);
            string levelDat = Path.Combine(dir, "level.dat");
            var nbt = NbtReader.ReadLevelDat(levelDat);

            DateTime lastPlayed = Directory.GetLastWriteTime(dir);
            if (nbt is not null && nbt.LastPlayed > 0) {
                try {
                    lastPlayed = DateTimeOffset.FromUnixTimeMilliseconds(nbt.LastPlayed).LocalDateTime;
                } catch { }
            }

            string dpDir = Path.Combine(dir, "datapacks");
            int dpCount = Directory.Exists(dpDir)
                ? Directory.EnumerateFileSystemEntries(dpDir).Count()
                : 0;

            string iconPath = Path.Combine(dir, "icon.png");
            list.Add(new WorldInfo {
                FolderName = folderName,
                FullPath = dir,
                WorldName = !string.IsNullOrWhiteSpace(nbt?.LevelName) ? nbt!.LevelName : folderName,
                GameMode = nbt?.GameModeDisplay ?? "未知",
                VersionName = nbt?.VersionName ?? "",
                SeedText = nbt?.Seed?.ToString() ?? "",
                LastPlayed = lastPlayed,
                SizeBytes = ComputeDirSizeSafe(dir),
                DataPackCount = dpCount,
                IconPath = File.Exists(iconPath) ? iconPath : ""
            });
        }

        return list.OrderByDescending(w => w.LastPlayed).ToList();
    }

    public static string BackupWorld(WorldInfo world, string backupDir) {
        Directory.CreateDirectory(backupDir);
        string safeName = Regex.Replace(world.FolderName, @"[\\/:*?""<>|]", "_");
        string zipName = $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.zip";
        string destPath = Path.Combine(backupDir, zipName);
        if (File.Exists(destPath)) File.Delete(destPath);
        ZipFile.CreateFromDirectory(world.FullPath, destPath, CompressionLevel.Optimal, includeBaseDirectory: true);
        return destPath;
    }

    public static string RestoreWorldBackup(string zipPath, string instanceIndiePath) {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("备份文件不存在", zipPath);
        string savesDir = Path.Combine(instanceIndiePath, "saves");
        Directory.CreateDirectory(savesDir);

        string baseName = Path.GetFileNameWithoutExtension(zipPath);
        using var archive = ZipFile.OpenRead(zipPath);
        bool hasLevelDatAtRoot = archive.Entries.Any(e => e.FullName.Equals("level.dat", StringComparison.OrdinalIgnoreCase));

        string targetDir;
        if (hasLevelDatAtRoot) {
            targetDir = EnsureUniqueDir(Path.Combine(savesDir, baseName));
            Directory.CreateDirectory(targetDir);
            archive.ExtractToDirectory(targetDir);
        } else {
            string? topFolder = archive.Entries
                .Select(e => e.FullName.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            string folderName = string.IsNullOrWhiteSpace(topFolder) ? baseName : topFolder!;
            string desired = Path.Combine(savesDir, folderName);
            if (Directory.Exists(desired)) {
                string unique = EnsureUniqueDir(desired + "_restored");
                Directory.CreateDirectory(unique);
                archive.ExtractToDirectory(unique);
                targetDir = unique;
            } else {
                archive.ExtractToDirectory(savesDir);
                targetDir = desired;
            }
        }
        return targetDir;
    }

    public static List<DataPackInfo> ListDataPacks(string worldDir) {
        var list = new List<DataPackInfo>();
        string dpDir = Path.Combine(worldDir, "datapacks");
        if (!Directory.Exists(dpDir)) return list;

        foreach (string entry in Directory.EnumerateFileSystemEntries(dpDir)) {
            bool isDir = Directory.Exists(entry);
            string name = Path.GetFileName(entry);
            bool disabled = name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            list.Add(new DataPackInfo {
                Name = disabled ? name.Substring(0, name.Length - ".disabled".Length) : name,
                FullPath = entry,
                IsEnabled = !disabled,
                IsDirectory = isDir
            });
        }
        return list.OrderByDescending(d => d.IsEnabled).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string ToggleDataPack(DataPackInfo dp) {
        string parent = Path.GetDirectoryName(dp.FullPath) ?? "";
        string targetPath = dp.IsEnabled
            ? dp.FullPath + ".disabled"
            : dp.FullPath.Substring(0, dp.FullPath.Length - ".disabled".Length);

        if (dp.IsDirectory) {
            Directory.Move(dp.FullPath, targetPath);
        } else {
            File.Move(dp.FullPath, targetPath);
        }
        dp.FullPath = targetPath;
        dp.IsEnabled = !dp.IsEnabled;
        return targetPath;
    }

    public static List<ScreenshotInfo> ScanScreenshots(string instanceIndiePath) {
        var list = new List<ScreenshotInfo>();
        string dir = Path.Combine(instanceIndiePath, "screenshots");
        if (!Directory.Exists(dir)) return list;

        string[] exts = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
        foreach (string file in Directory.EnumerateFiles(dir)) {
            string ext = Path.GetExtension(file);
            if (!exts.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;
            try {
                var fi = new FileInfo(file);
                list.Add(new ScreenshotInfo {
                    FileName = fi.Name,
                    FullPath = fi.FullName,
                    CreatedTime = fi.LastWriteTime,
                    SizeBytes = fi.Length
                });
            } catch { }
        }
        return list.OrderByDescending(s => s.CreatedTime).ToList();
    }

    private static string EnsureUniqueDir(string path) {
        if (!Directory.Exists(path)) return path;
        for (int i = 1; i < 999; i++) {
            string candidate = $"{path}_{i}";
            if (!Directory.Exists(candidate)) return candidate;
        }
        return $"{path}_{DateTime.Now:HHmmss}";
    }

    public static long ComputeDirSizeSafe(string dir) {
        long total = 0;
        try {
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) {
                try { total += new FileInfo(file).Length; } catch { }
            }
        } catch { }
        return total;
    }

    public static string FormatBytes(long bytes) {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F2} MB";
        return $"{mb / 1024.0:F2} GB";
    }
}
