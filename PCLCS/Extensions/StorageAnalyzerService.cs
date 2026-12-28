using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PCLCS;

/// <summary>
/// 异步可取消的 .minecraft 存储占用分析与安全垃圾清理服务。
/// </summary>
public static class StorageAnalyzerService {

    public sealed class StorageEntry {
        public string Category { get; set; } = "";
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public long SizeBytes { get; set; }
        public int FileCount { get; set; }
        public string SizeDisplay => WorldAndScreenshotService.FormatBytes(SizeBytes);
    }

    public sealed class StorageReport {
        public long TotalBytes { get; set; }
        public long CleanableBytes { get; set; }
        public List<StorageEntry> Entries { get; set; } = new();
        public string TotalDisplay => WorldAndScreenshotService.FormatBytes(TotalBytes);
        public string CleanableDisplay => WorldAndScreenshotService.FormatBytes(CleanableBytes);
    }

    public static async Task<StorageReport> AnalyzeAsync(
        string mcFolder,
        string pclTempFolder,
        IProgress<string>? progress = null,
        CancellationToken ct = default) {

        return await Task.Run(() => {
            var report = new StorageReport();
            var entries = new List<StorageEntry>();

            // 1. 扫描共享 assets / libraries / logs
            AddIfExists(entries, "共享资源", "assets（音效与材质）", Path.Combine(mcFolder, "assets"), progress, ct);
            AddIfExists(entries, "共享依赖", "libraries（运行库）", Path.Combine(mcFolder, "libraries"), progress, ct);
            AddIfExists(entries, "全局日志", "logs / crash-reports", Path.Combine(mcFolder, "logs"), progress, ct);

            // 2. 逐个扫描 versions 下的实例
            string versionsDir = Path.Combine(mcFolder, "versions");
            if (Directory.Exists(versionsDir)) {
                foreach (string verDir in Directory.EnumerateDirectories(versionsDir)) {
                    ct.ThrowIfCancellationRequested();
                    string verName = Path.GetFileName(verDir);
                    AddIfExists(entries, "游戏实例", verName, verDir, progress, ct);
                }
            }

            // 3. 扫描 PCL 临时缓存目录
            if (!string.IsNullOrWhiteSpace(pclTempFolder) && Directory.Exists(pclTempFolder)) {
                AddIfExists(entries, "启动器缓存", "PCL 临时缓存", pclTempFolder, progress, ct);
            }

            // 4. 统计可安全清理大小（过期 .log.gz、旧崩溃报告、PCL 缓存）
            long cleanable = 0;
            foreach (string file in EnumerateCleanableFiles(mcFolder, pclTempFolder, ct)) {
                try { cleanable += new FileInfo(file).Length; } catch { }
            }

            report.Entries = entries.OrderByDescending(e => e.SizeBytes).ToList();
            report.TotalBytes = entries.Sum(e => e.SizeBytes);
            report.CleanableBytes = cleanable;
            return report;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 安全清理过期压缩日志 (.log.gz)、超过 14 天的崩溃报告以及 PCL 临时缓存（绝不触碰存档、Mod、截图或配置）。
    /// </summary>
    public static async Task<(int DeletedFiles, long FreedBytes)> CleanSafeGarbageAsync(
        string mcFolder,
        string pclTempFolder,
        CancellationToken ct = default) {

        return await Task.Run(() => {
            int deleted = 0;
            long freed = 0;
            foreach (string file in EnumerateCleanableFiles(mcFolder, pclTempFolder, ct)) {
                ct.ThrowIfCancellationRequested();
                try {
                    long len = new FileInfo(file).Length;
                    File.Delete(file);
                    deleted++;
                    freed += len;
                } catch {
                    // 被占用的文件自动跳过
                }
            }
            return (deleted, freed);
        }, ct).ConfigureAwait(false);
    }

    private static IEnumerable<string> EnumerateCleanableFiles(string mcFolder, string pclTempFolder, CancellationToken ct) {
        var result = new List<string>();
        DateTime crashCutoff = DateTime.Now.AddDays(-14);

        // 全局与各实例下的 logs/*.log.gz 和过期 crash-reports
        var scanRoots = new List<string>();
        if (Directory.Exists(mcFolder)) scanRoots.Add(mcFolder);
        string versionsDir = Path.Combine(mcFolder, "versions");
        if (Directory.Exists(versionsDir)) {
            scanRoots.AddRange(Directory.EnumerateDirectories(versionsDir));
        }

        foreach (string root in scanRoots) {
            ct.ThrowIfCancellationRequested();
            string logDir = Path.Combine(root, "logs");
            if (Directory.Exists(logDir)) {
                try {
                    result.AddRange(Directory.EnumerateFiles(logDir, "*.log.gz", SearchOption.TopDirectoryOnly));
                } catch { }
            }
            string crashDir = Path.Combine(root, "crash-reports");
            if (Directory.Exists(crashDir)) {
                try {
                    result.AddRange(Directory.EnumerateFiles(crashDir, "*.txt", SearchOption.TopDirectoryOnly)
                        .Where(f => File.GetLastWriteTime(f) < crashCutoff));
                } catch { }
            }
        }

        // PCL 临时缓存目录中的 Download/Cache 文件
        if (!string.IsNullOrWhiteSpace(pclTempFolder) && Directory.Exists(pclTempFolder)) {
            string cacheSub = Path.Combine(pclTempFolder, "Cache");
            if (Directory.Exists(cacheSub)) {
                try {
                    result.AddRange(Directory.EnumerateFiles(cacheSub, "*", SearchOption.AllDirectories));
                } catch { }
            }
            string dlSub = Path.Combine(pclTempFolder, "Download");
            if (Directory.Exists(dlSub)) {
                try {
                    result.AddRange(Directory.EnumerateFiles(dlSub, "*", SearchOption.AllDirectories));
                } catch { }
            }
        }

        return result;
    }

    private static void AddIfExists(List<StorageEntry> list, string category, string name, string dir, IProgress<string>? progress, CancellationToken ct) {
        if (!Directory.Exists(dir)) return;
        progress?.Report($"正在扫描：{name}...");
        long size = 0;
        int count = 0;
        try {
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) {
                ct.ThrowIfCancellationRequested();
                try {
                    size += new FileInfo(file).Length;
                    count++;
                } catch { }
            }
        } catch { }
        list.Add(new StorageEntry {
            Category = category,
            Name = name,
            FullPath = dir,
            SizeBytes = size,
            FileCount = count
        });
    }
}
