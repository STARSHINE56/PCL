using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PCLCS;

/// <summary>
/// 跨实例 servers.dat 与 options.txt 白名单键位同步服务。
/// </summary>
public static class InstanceSyncService {

    public const string DefaultOptionKeys = "lang,autoJump,fov,gamma,guiScale,renderDistance,maxFps,soundCategory_master,soundCategory_music,soundCategory_ambient,soundCategory_players";

    private static HashSet<string> ParseKeys(string? csv) {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string src = string.IsNullOrWhiteSpace(csv) ? DefaultOptionKeys : csv!;
        foreach (string part in src.Split(new[] { ',', ';', '\n', '\r', ' ' }, StringSplitOptions.RemoveEmptyEntries)) {
            set.Add(part.Trim());
        }
        return set;
    }

    /// <summary>
    /// 启动游戏前，将全局同步目录中的 servers.dat 与白名单 options.txt 键位合并写入目标实例。
    /// </summary>
    public static string SyncBeforeLaunch(string instanceIndiePath, string syncDir, bool syncServers, bool syncOptions, string? optionKeysCsv) {
        if (string.IsNullOrWhiteSpace(instanceIndiePath) || (!syncServers && !syncOptions)) return "";
        try {
            Directory.CreateDirectory(syncDir);
            Directory.CreateDirectory(instanceIndiePath);
            var notes = new List<string>();

            if (syncServers) {
                string globalServers = Path.Combine(syncDir, "servers.dat");
                string localServers = Path.Combine(instanceIndiePath, "servers.dat");
                if (File.Exists(globalServers)) {
                    if (!File.Exists(localServers) || File.GetLastWriteTimeUtc(globalServers) >= File.GetLastWriteTimeUtc(localServers)) {
                        File.Copy(globalServers, localServers, overwrite: true);
                        notes.Add("已同步全局服务器列表");
                    }
                } else if (File.Exists(localServers)) {
                    File.Copy(localServers, globalServers, overwrite: true);
                    notes.Add("已初始化全局服务器列表");
                }
            }

            if (syncOptions) {
                string globalOpt = Path.Combine(syncDir, "shared_options.txt");
                string localOpt = Path.Combine(instanceIndiePath, "options.txt");
                var keys = ParseKeys(optionKeysCsv);
                if (File.Exists(globalOpt)) {
                    var sharedMap = ReadOptionsFile(globalOpt);
                    var filtered = sharedMap.Where(kv => keys.Contains(kv.Key)).ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
                    if (filtered.Count > 0) {
                        MergeIntoOptionsFile(localOpt, filtered);
                        notes.Add($"已合并 {filtered.Count} 项共享游戏设置");
                    }
                } else if (File.Exists(localOpt)) {
                    ExtractKeysToShared(localOpt, globalOpt, keys);
                    notes.Add("已从当前实例初始化共享游戏设置");
                }
            }

            return string.Join("；", notes);
        } catch {
            return "";
        }
    }

    /// <summary>
    /// 游戏退出后，将实例中新变更的 servers.dat 与白名单 options.txt 键位回写至全局同步目录。
    /// </summary>
    public static void SyncAfterExit(string instanceIndiePath, string syncDir, bool syncServers, bool syncOptions, string? optionKeysCsv) {
        if (string.IsNullOrWhiteSpace(instanceIndiePath) || (!syncServers && !syncOptions)) return;
        try {
            Directory.CreateDirectory(syncDir);

            if (syncServers) {
                string globalServers = Path.Combine(syncDir, "servers.dat");
                string localServers = Path.Combine(instanceIndiePath, "servers.dat");
                if (File.Exists(localServers) && (!File.Exists(globalServers) || File.GetLastWriteTimeUtc(localServers) > File.GetLastWriteTimeUtc(globalServers))) {
                    File.Copy(localServers, globalServers, overwrite: true);
                }
            }

            if (syncOptions) {
                string globalOpt = Path.Combine(syncDir, "shared_options.txt");
                string localOpt = Path.Combine(instanceIndiePath, "options.txt");
                if (File.Exists(localOpt)) {
                    ExtractKeysToShared(localOpt, globalOpt, ParseKeys(optionKeysCsv));
                }
            }
        } catch {
            // 退出回写失败不影响主流程
        }
    }

    /// <summary>
    /// 手动用指定实例覆盖初始化全局同步模板。
    /// </summary>
    public static string SeedFromInstance(string instanceIndiePath, string syncDir, string? optionKeysCsv) {
        Directory.CreateDirectory(syncDir);
        int copied = 0;
        string localServers = Path.Combine(instanceIndiePath, "servers.dat");
        if (File.Exists(localServers)) {
            File.Copy(localServers, Path.Combine(syncDir, "servers.dat"), overwrite: true);
            copied++;
        }
        string localOpt = Path.Combine(instanceIndiePath, "options.txt");
        if (File.Exists(localOpt)) {
            ExtractKeysToShared(localOpt, Path.Combine(syncDir, "shared_options.txt"), ParseKeys(optionKeysCsv));
            copied++;
        }
        return copied > 0 ? $"已从当前实例更新全局同步模板（共 {copied} 项配置）" : "当前实例未找到 servers.dat 或 options.txt。";
    }

    private static Dictionary<string, string> ReadOptionsFile(string path) {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return map;
        foreach (string line in File.ReadAllLines(path, Encoding.UTF8)) {
            int idx = line.IndexOf(':');
            if (idx <= 0) continue;
            string k = line.Substring(0, idx).Trim();
            string v = line.Substring(idx + 1);
            map[k] = v;
        }
        return map;
    }

    private static void MergeIntoOptionsFile(string localOptPath, Dictionary<string, string> overrides) {
        var lines = File.Exists(localOptPath) ? File.ReadAllLines(localOptPath, Encoding.UTF8).ToList() : new List<string>();
        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < lines.Count; i++) {
            int idx = lines[i].IndexOf(':');
            if (idx <= 0) continue;
            string key = lines[i].Substring(0, idx).Trim();
            if (overrides.TryGetValue(key, out string? val)) {
                lines[i] = $"{key}:{val}";
                applied.Add(key);
            }
        }
        foreach (var kv in overrides) {
            if (!applied.Contains(kv.Key)) {
                lines.Add($"{kv.Key}:{kv.Value}");
            }
        }
        File.WriteAllLines(localOptPath, lines, new UTF8Encoding(false));
    }

    private static void ExtractKeysToShared(string localOptPath, string globalOptPath, HashSet<string> keys) {
        var localMap = ReadOptionsFile(localOptPath);
        var sharedMap = ReadOptionsFile(globalOptPath);
        foreach (var kv in localMap) {
            if (keys.Contains(kv.Key)) {
                sharedMap[kv.Key] = kv.Value;
            }
        }
        var outLines = sharedMap.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key}:{k.Value}");
        File.WriteAllLines(globalOptPath, outLines, new UTF8Encoding(false));
    }
}
