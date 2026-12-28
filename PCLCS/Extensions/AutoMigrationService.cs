using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 首次启动全盘放宽扫描与原版 PCL 完整迁移服务：
/// 覆盖 PCL 数据目录、%APPDATA%\PCL、HKCU\Software\PCL 注册表、有效 .minecraft 游戏目录、以及真实存在的 Java 运行环境。
/// </summary>
public static class AutoMigrationService {

    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase) {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData",
        "$Recycle.Bin", "System Volume Information", "PerfLogs", "Recovery",
        "MSOCache", "Intel", "AMD", "NVIDIA", "node_modules", ".git", ".vs",
        "AppData", "OneDriveTemp", "Config.Msi"
    };

    public sealed class DiscoveredMcFolder {
        public string Path { get; set; } = "";
        public string Label { get; set; } = "";
        public int VersionCount { get; set; }
        public bool HasPclIni { get; set; }
        public bool AlreadyRegistered { get; set; }
        public string DisplayText =>
            $"{Label} → {Path}（{VersionCount} 个版本{(HasPclIni ? "，含 PCL.ini" : "")}{(AlreadyRegistered ? "，已登记" : "，新发现")}）";
    }

    public sealed class ScanResult {
        public string CurrentBaseDir { get; set; } = "";
        public bool CurrentDirAlreadyHasPcl { get; set; }
        public List<string> OfficialPclDirs { get; set; } = new();
        public string CurrentAppDataPclDir { get; set; } = "";
        public int CurrentAppDataFileCount { get; set; }
        public List<string> BackupAppDataPclDirs { get; set; } = new();
        public bool HasOfficialRegistry { get; set; }
        public string RegistryLoginSummary { get; set; } = "";
        public List<string> FoundRegBackupFiles { get; set; } = new();
        public List<DiscoveredMcFolder> McFolders { get; set; } = new();
        public List<string> DeadRegisteredMcFolders { get; set; } = new();
        public List<string> ValidJavaPaths { get; set; } = new();
        public int DeadJavaCount { get; set; }
        public bool HasAnythingToMigrate =>
            OfficialPclDirs.Count > 0 ||
            BackupAppDataPclDirs.Count > 0 ||
            McFolders.Any(m => !m.AlreadyRegistered) ||
            DeadRegisteredMcFolders.Count > 0 ||
            ValidJavaPaths.Count > 0 ||
            DeadJavaCount > 0;
    }

    public sealed class MigrationOptions {
        public bool SyncPclDir { get; set; } = true;
        public string? SelectedSourcePclDir { get; set; }
        public bool SyncAppDataPcl { get; set; } = true;
        public bool SyncMcFoldersAndRegistry { get; set; } = true;
        public bool CleanDeadMcFolders { get; set; } = true;
        public bool SyncJavaPaths { get; set; } = true;
    }

    public static string GetMarkerPath(string currentBaseDir) =>
        Path.Combine(currentBaseDir, "PCL", ".auto_migrated_v1");

    public static bool ShouldRunFirstLaunchScan(string currentBaseDir) =>
        !File.Exists(GetMarkerPath(currentBaseDir));

    public static void MarkMigrationHandled(string currentBaseDir) {
        try {
            string marker = GetMarkerPath(currentBaseDir);
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), new UTF8Encoding(false));
        } catch { }
    }

    public static string? LastSilentMigrationHint { get; private set; }

    /// <summary>
    /// 在主窗口与 Settings 加载之前静默执行首次无缝迁移：
    /// 自动同步原版 PCL 配置/资源、清理失效路径并登记所有有效 .minecraft 目录与 Java，
    /// 让主窗口首次打开即直接呈现原版游戏配置、主题、版本与 Java，无需弹窗打断或重启。
    /// </summary>
    public static bool RunSilentFirstLaunchMigration(string currentBaseDir) {
        if (!ShouldRunFirstLaunchScan(currentBaseDir)) return false;
        try {
            var scan = BroadScan(currentBaseDir);
            if (!scan.HasAnythingToMigrate) {
                MarkMigrationHandled(currentBaseDir);
                return false;
            }
            var opts = new MigrationOptions {
                SyncPclDir = true,
                SelectedSourcePclDir = scan.OfficialPclDirs.FirstOrDefault(),
                SyncAppDataPcl = true,
                SyncMcFoldersAndRegistry = true,
                CleanDeadMcFolders = true,
                SyncJavaPaths = true
            };
            ExecuteMigration(scan, opts, currentBaseDir);
            LastSilentMigrationHint = $"已自动无缝衔接原版配置（{scan.McFolders.Count} 个游戏目录，{scan.ValidJavaPaths.Count} 个 Java）！";
            return true;
        } catch {
            MarkMigrationHandled(currentBaseDir);
            return false;
        }
    }

    /// <summary>
    /// 放宽目录限制，跨所有本地固定磁盘与常见用户目录自动扫描原版 PCL 完整数据。
    /// </summary>
    public static ScanResult BroadScan(string currentBaseDir) {
        var result = new ScanResult {
            CurrentBaseDir = currentBaseDir,
            CurrentDirAlreadyHasPcl = File.Exists(Path.Combine(currentBaseDir, "PCL", "Setup.ini")),
            CurrentAppDataPclDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCL")
        };

        if (Directory.Exists(result.CurrentAppDataPclDir)) {
            try {
                result.CurrentAppDataFileCount = Directory.EnumerateFiles(result.CurrentAppDataPclDir).Count();
            } catch { }
        }

        string currentPclFull = NormalizeDir(Path.Combine(currentBaseDir, "PCL"));
        var pclCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var backupAppDataCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var regBackupFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mcFolderMap = new Dictionary<string, DiscoveredMcFolder>(StringComparer.OrdinalIgnoreCase);
        var registeredMcSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var javaPathSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. 读取注册表 HKCU\Software\PCL
        try {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\PCL");
            if (key is not null) {
                result.HasOfficialRegistry = true;
                string loginType = key.GetValue("LoginType")?.ToString() ?? "未设置";
                bool hasMs = !string.IsNullOrWhiteSpace(key.GetValue("LoginMsJson") as string) ||
                             !string.IsNullOrWhiteSpace(key.GetValue("CacheMsV2Name") as string);
                bool hasAuth = !string.IsNullOrWhiteSpace(key.GetValue("CacheAuthName") as string) ||
                               !string.IsNullOrWhiteSpace(key.GetValue("LoginAuthEmail") as string);
                result.RegistryLoginSummary = $"已检测到 HKCU\\Software\\PCL（登录模式={loginType}，原版微软账号={(hasMs ? "有" : "无")}，第三方/LittleSkin={(hasAuth ? "有" : "无")}）";

                // 读取已登记的 LaunchFolders
                string? launchFolders = key.GetValue("LaunchFolders") as string;
                if (!string.IsNullOrWhiteSpace(launchFolders)) {
                    foreach (string entry in launchFolders!.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)) {
                        int idx = entry.IndexOf('>');
                        string label = idx >= 0 ? entry.Substring(0, idx).Trim() : "";
                        string path = idx >= 0 ? entry.Substring(idx + 1).Trim() : entry.Trim();
                        string norm = NormalizeDir(path);
                        if (string.IsNullOrEmpty(norm)) continue;

                        if (Directory.Exists(norm)) {
                            registeredMcSet.Add(norm);
                            AddOrUpdateMcFolder(mcFolderMap, norm, label, alreadyRegistered: true);
                            // 顺带探测同盘符/父目录下的 PCL 文件夹
                            TryAddPclCandidate(pclCandidates, Path.Combine(Path.GetPathRoot(norm) ?? "", "PCL"), currentPclFull);
                            string? parent = Directory.GetParent(norm)?.FullName;
                            if (!string.IsNullOrEmpty(parent)) {
                                TryAddPclCandidate(pclCandidates, Path.Combine(parent!, "PCL"), currentPclFull);
                            }
                        } else {
                            result.DeadRegisteredMcFolders.Add(path);
                        }
                    }
                }

                // 读取旧 Java 缓存并统计失效路径
                string? oldJavaJson = key.GetValue("LaunchArgumentJavaAll") as string;
                if (!string.IsNullOrWhiteSpace(oldJavaJson)) {
                    try {
                        var arr = JArray.Parse(oldJavaJson!);
                        foreach (var item in arr) {
                            string? p = item["Path"]?.Value<string>();
                            if (string.IsNullOrWhiteSpace(p)) continue;
                            string javaw = ResolveJavawExe(p!);
                            if (!string.IsNullOrEmpty(javaw)) {
                                javaPathSet.Add(javaw);
                            } else {
                                result.DeadJavaCount++;
                            }
                        }
                    } catch { }
                }
            } else {
                result.RegistryLoginSummary = "未检测到原版 HKCU\\Software\\PCL（将使用默认全局配置）";
            }
        } catch (Exception ex) {
            result.RegistryLoginSummary = $"读取注册表失败：{ex.Message}";
        }

        // 2. 放宽扫描所有本地固定磁盘（深度 0~2）与常见用户目录
        var rootsToScan = new List<string>();
        try {
            foreach (var d in DriveInfo.GetDrives()) {
                if (d.IsReady && d.DriveType == DriveType.Fixed) {
                    rootsToScan.Add(d.RootDirectory.FullName);
                }
            }
        } catch { }

        string[] userRoots = {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        foreach (string ur in userRoots) {
            if (!string.IsNullOrWhiteSpace(ur) && Directory.Exists(ur)) {
                rootsToScan.Add(ur);
            }
        }

        foreach (string root in rootsToScan.Distinct(StringComparer.OrdinalIgnoreCase)) {
            ScanDirectoryBounded(root, 0, 2, currentPclFull, pclCandidates, backupAppDataCandidates, regBackupFiles, mcFolderMap, registeredMcSet, javaPathSet);
        }

        // 检查 %APPDATA%\.minecraft
        string roamingMc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
        if (Directory.Exists(roamingMc) && IsRealMcFolder(roamingMc)) {
            string norm = NormalizeDir(roamingMc);
            AddOrUpdateMcFolder(mcFolderMap, norm, "AppData", registeredMcSet.Contains(norm));
        }

        // 3. 放宽扫描系统常见 Java 运行环境目录
        ScanCommonJavaLocations(javaPathSet);

        result.OfficialPclDirs = pclCandidates
            .OrderByDescending(d => File.Exists(Path.Combine(d, "Setup.ini")))
            .ThenByDescending(d => Directory.Exists(Path.Combine(d, "Pictures")) || Directory.Exists(Path.Combine(d, "Musics")))
            .ThenBy(d => d.Length)
            .ToList();
        result.BackupAppDataPclDirs = backupAppDataCandidates.ToList();
        result.FoundRegBackupFiles = regBackupFiles.ToList();
        result.McFolders = mcFolderMap.Values
            .OrderByDescending(m => m.VersionCount)
            .ThenByDescending(m => m.HasPclIni)
            .ToList();
        result.ValidJavaPaths = javaPathSet
            .OrderByDescending(p => p.Contains("17") || p.Contains("21"))
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return result;
    }

    /// <summary>
    /// 按用户勾选执行自动迁移。
    /// </summary>
    public static string ExecuteMigration(ScanResult scan, MigrationOptions opts, string currentBaseDir) {
        var log = new StringBuilder();

        // 1. 同步原版 PCL 数据目录
        if (opts.SyncPclDir) {
            string? srcPcl = opts.SelectedSourcePclDir ?? scan.OfficialPclDirs.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(srcPcl) && Directory.Exists(srcPcl)) {
                string destPcl = Path.Combine(currentBaseDir, "PCL");
                if (string.Equals(NormalizeDir(srcPcl!), NormalizeDir(destPcl), StringComparison.OrdinalIgnoreCase)) {
                    log.AppendLine($"- PCL 目录：已在同一目录（{destPcl}），天然实时共享。");
                } else {
                    Directory.CreateDirectory(destPcl);
                    int copied = 0;
                    string[] files = { "Setup.ini", "Custom.xaml", "Logo.png", "config.json", "JavaWrapper.jar", "LatestLaunch.bat" };
                    foreach (string f in files) {
                        string s = Path.Combine(srcPcl!, f);
                        if (File.Exists(s)) {
                            TryCopyFile(s, Path.Combine(destPcl, f));
                            copied++;
                        }
                    }
                    // 复制 lib*.dll
                    try {
                        foreach (string dll in Directory.EnumerateFiles(srcPcl!, "lib*.dll")) {
                            TryCopyFile(dll, Path.Combine(destPcl, Path.GetFileName(dll)));
                            copied++;
                        }
                    } catch { }
                    string[] dirs = { "Pictures", "Musics", "Help" };
                    foreach (string d in dirs) {
                        string s = Path.Combine(srcPcl!, d);
                        if (Directory.Exists(s)) {
                            CopyDirSafe(s, Path.Combine(destPcl, d));
                            copied++;
                        }
                    }
                    log.AppendLine($"- PCL 目录：已从 {srcPcl} 同步 {copied} 项配置与资源到 {destPcl}。");
                }
            } else {
                log.AppendLine("- PCL 目录：当前目录已就绪，无需额外复制。");
            }
        }

        // 2. 用户级运行数据 %APPDATA%\PCL
        if (opts.SyncAppDataPcl) {
            Directory.CreateDirectory(scan.CurrentAppDataPclDir);
            string? backupAppData = scan.BackupAppDataPclDirs.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(backupAppData) && Directory.Exists(backupAppData)) {
                int added = CopyDirMissingOnly(backupAppData!, scan.CurrentAppDataPclDir);
                log.AppendLine($"- 用户级运行数据：已从备份 {backupAppData} 补全 {added} 个文件到 {scan.CurrentAppDataPclDir}。");
            } else {
                log.AppendLine($"- 用户级运行数据：直接复用 {scan.CurrentAppDataPclDir}（现有 {scan.CurrentAppDataFileCount} 个文件）。");
            }
        }

        // 3. 注册表 LaunchFolders 与游戏目录登记
        if (opts.SyncMcFoldersAndRegistry) {
            try {
                using var key = Registry.CurrentUser.CreateSubKey(@"Software\PCL");
                var entries = new List<(string Label, string Path)>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var mc in scan.McFolders) {
                    string pWithSlash = mc.Path.EndsWith("\\") ? mc.Path : mc.Path + "\\";
                    if (seen.Add(NormalizeDir(pWithSlash))) {
                        entries.Add((string.IsNullOrWhiteSpace(mc.Label) ? SuggestFolderLabel(mc.Path) : mc.Label, pWithSlash));
                    }
                }

                if (!opts.CleanDeadMcFolders) {
                    foreach (string dead in scan.DeadRegisteredMcFolders) {
                        string pWithSlash = dead.EndsWith("\\") ? dead : dead + "\\";
                        if (seen.Add(NormalizeDir(pWithSlash))) {
                            entries.Add((SuggestFolderLabel(dead), pWithSlash));
                        }
                    }
                }

                if (entries.Count > 0) {
                    string joined = string.Join("|", entries.Select(e => $"{e.Label}>{e.Path}"));
                    key.SetValue("LaunchFolders", joined, RegistryValueKind.String);

                    // 若当前 Setup.ini 已选中有效目录则保留原选择，否则自动指向版本最多的目录
                    string setupIni = Path.Combine(currentBaseDir, "PCL", "Setup.ini");
                    string existingSel = ReadIniKey(setupIni, "LaunchFolderSelect");
                    if (existingSel.Contains("$") && !string.IsNullOrWhiteSpace(opts.SelectedSourcePclDir)) {
                        string? srcParent = Directory.GetParent(opts.SelectedSourcePclDir!)?.FullName;
                        if (!string.IsNullOrEmpty(srcParent)) {
                            existingSel = existingSel.Replace("$", srcParent!.EndsWith("\\") ? srcParent : srcParent + "\\");
                        }
                    }
                    string chosenFolder = (!string.IsNullOrWhiteSpace(existingSel) && Directory.Exists(existingSel))
                        ? (existingSel.EndsWith("\\") ? existingSel : existingSel + "\\")
                        : entries[0].Path;
                    UpdateIniKey(setupIni, "LaunchFolderSelect", chosenFolder);
                    log.AppendLine($"- 游戏目录：已登记 {entries.Count} 个有效 .minecraft 目录" +
                                   (opts.CleanDeadMcFolders && scan.DeadRegisteredMcFolders.Count > 0 ? $"（已清理 {scan.DeadRegisteredMcFolders.Count} 个失效目录）" : "") +
                                   $"，默认选中 {chosenFolder}。");
                }
            } catch (Exception ex) {
                log.AppendLine($"- 游戏目录登记失败：{ex.Message}");
            }
        }

        // 4. Java 运行环境写入与失效缓存清理
        if (opts.SyncJavaPaths && scan.ValidJavaPaths.Count > 0) {
            try {
                using var key = Registry.CurrentUser.CreateSubKey(@"Software\PCL");
                var arr = new JArray();
                foreach (string javaw in scan.ValidJavaPaths) {
                    string? binDir = Path.GetDirectoryName(javaw);
                    if (!string.IsNullOrEmpty(binDir)) {
                        arr.Add(new JObject { ["Path"] = binDir!.EndsWith("\\") ? binDir : binDir + "\\" });
                    }
                }
                key.SetValue("LaunchArgumentJavaAll", arr.ToString(Formatting.None), RegistryValueKind.String);
                log.AppendLine($"- Java 运行环境：已登记 {arr.Count} 个真实存在的 Java" +
                               (scan.DeadJavaCount > 0 ? $"（已清理 {scan.DeadJavaCount} 个失效缓存）" : "") + "。");
            } catch (Exception ex) {
                log.AppendLine($"- Java 列表写入失败：{ex.Message}");
            }
        }

        MarkMigrationHandled(currentBaseDir);
        log.AppendLine();
        log.AppendLine("提示：由于微软 OAuth 刷新令牌与客户端 ID 绑定，首次使用增强版需在主界面登录一次正版/LittleSkin 账号；此后与原版 PCL2 来回切换均互不影响。");
        return log.ToString().TrimEnd();
    }

    private static void ScanDirectoryBounded(
        string dir, int depth, int maxDepth, string currentPclFull,
        HashSet<string> pclCandidates, HashSet<string> backupAppDataCandidates,
        HashSet<string> regBackupFiles, Dictionary<string, DiscoveredMcFolder> mcFolderMap,
        HashSet<string> registeredMcSet, HashSet<string> javaPathSet) {

        IEnumerable<string> subDirs;
        try {
            subDirs = Directory.EnumerateDirectories(dir);
        } catch {
            return;
        }

        // 检查当前目录是否有 .reg 备份文件（仅深度 >= 1，避免扫盘符根目录杂文件）
        if (depth >= 1) {
            try {
                foreach (string f in Directory.EnumerateFiles(dir, "*PCL*.reg")) {
                    regBackupFiles.Add(f);
                }
            } catch { }
        }

        foreach (string sub in subDirs) {
            string name = Path.GetFileName(sub);
            if (string.IsNullOrEmpty(name)) continue;

            // 发现 .minecraft
            if (name.Equals(".minecraft", StringComparison.OrdinalIgnoreCase)) {
                if (IsRealMcFolder(sub)) {
                    string norm = NormalizeDir(sub);
                    AddOrUpdateMcFolder(mcFolderMap, norm, SuggestFolderLabel(norm), registeredMcSet.Contains(norm));
                }
                continue;
            }

            // 发现 PCL 数据目录
            if (name.Equals("PCL", StringComparison.OrdinalIgnoreCase)) {
                TryAddPclCandidate(pclCandidates, sub, currentPclFull);
                continue;
            }

            // 发现备份目录中的 AppData_PCL
            if (name.Equals("AppData_PCL", StringComparison.OrdinalIgnoreCase)) {
                backupAppDataCandidates.Add(NormalizeDir(sub));
                continue;
            }

            // 发现 Java / JDK 目录（如 D:\Java 或 备份\Java）
            if (name.Equals("Java", StringComparison.OrdinalIgnoreCase) || name.Equals("JDK", StringComparison.OrdinalIgnoreCase)) {
                ScanJavaParentDir(sub, javaPathSet);
                continue;
            }

            if (SkipDirNames.Contains(name)) continue;
            if (name.StartsWith("$") || name.StartsWith(".")) continue;

            if (depth < maxDepth) {
                ScanDirectoryBounded(sub, depth + 1, maxDepth, currentPclFull, pclCandidates, backupAppDataCandidates, regBackupFiles, mcFolderMap, registeredMcSet, javaPathSet);
            }
        }
    }

    private static void ScanCommonJavaLocations(HashSet<string> javaPathSet) {
        var parents = new List<string> {
            @"C:\Program Files\Microsoft",
            @"C:\Program Files\Java",
            @"C:\Program Files\Eclipse Adoptium",
            @"C:\Program Files\AdoptOpenJDK",
            @"C:\Program Files\Zulu",
            @"C:\Program Files\BellSoft",
            @"C:\Program Files\Amazon Corretto",
            @"C:\Program Files\Temurin",
            @"C:\Program Files\GraalVM",
            @"C:\Program Files (x86)\Java"
        };

        string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome)) {
            string jw = ResolveJavawExe(javaHome!);
            if (!string.IsNullOrEmpty(jw)) javaPathSet.Add(jw);
        }

        foreach (string parent in parents) {
            ScanJavaParentDir(parent, javaPathSet);
        }
    }

    private static void ScanJavaParentDir(string parentDir, HashSet<string> javaPathSet) {
        if (!Directory.Exists(parentDir)) return;
        string direct = ResolveJavawExe(parentDir);
        if (!string.IsNullOrEmpty(direct)) javaPathSet.Add(direct);
        try {
            foreach (string sub in Directory.EnumerateDirectories(parentDir)) {
                string jw = ResolveJavawExe(sub);
                if (!string.IsNullOrEmpty(jw)) javaPathSet.Add(jw);
            }
        } catch { }
    }

    private static string ResolveJavawExe(string pathOrDir) {
        try {
            string p = pathOrDir.Trim().Trim('"');
            if (File.Exists(p) && p.EndsWith("javaw.exe", StringComparison.OrdinalIgnoreCase)) return Path.GetFullPath(p);
            string c1 = Path.Combine(p, "javaw.exe");
            if (File.Exists(c1)) return Path.GetFullPath(c1);
            string c2 = Path.Combine(p, "bin", "javaw.exe");
            if (File.Exists(c2)) return Path.GetFullPath(c2);
        } catch { }
        return "";
    }

    private static void TryAddPclCandidate(HashSet<string> candidates, string dir, string currentPclFull) {
        try {
            if (!Directory.Exists(dir)) return;
            string norm = NormalizeDir(dir);
            if (string.Equals(norm, currentPclFull, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(Path.Combine(norm, "Setup.ini")) ||
                File.Exists(Path.Combine(norm, "Custom.xaml")) ||
                Directory.Exists(Path.Combine(norm, "Pictures")) ||
                Directory.Exists(Path.Combine(norm, "Musics"))) {
                candidates.Add(norm);
            }
        } catch { }
    }

    private static bool IsRealMcFolder(string dir) {
        try {
            if (File.Exists(Path.Combine(dir, "PCL.ini")) || File.Exists(Path.Combine(dir, "launcher_profiles.json"))) return true;
            string verDir = Path.Combine(dir, "versions");
            return Directory.Exists(verDir) && Directory.EnumerateDirectories(verDir).Any();
        } catch {
            return false;
        }
    }

    private static void AddOrUpdateMcFolder(Dictionary<string, DiscoveredMcFolder> map, string normPath, string label, bool alreadyRegistered) {
        if (map.TryGetValue(normPath, out var existing)) {
            if (alreadyRegistered) existing.AlreadyRegistered = true;
            if (!string.IsNullOrWhiteSpace(label)) existing.Label = label;
            return;
        }
        int verCount = 0;
        try {
            string verDir = Path.Combine(normPath, "versions");
            if (Directory.Exists(verDir)) verCount = Directory.EnumerateDirectories(verDir).Count();
        } catch { }
        map[normPath] = new DiscoveredMcFolder {
            Path = normPath,
            Label = string.IsNullOrWhiteSpace(label) ? SuggestFolderLabel(normPath) : label,
            VersionCount = verCount,
            HasPclIni = File.Exists(Path.Combine(normPath, "PCL.ini")),
            AlreadyRegistered = alreadyRegistered
        };
    }

    private static string SuggestFolderLabel(string mcPath) {
        try {
            string? parent = Directory.GetParent(mcPath.TrimEnd('\\', '/'))?.Name;
            if (!string.IsNullOrWhiteSpace(parent)) return parent!.TrimEnd(':');
        } catch { }
        return "Minecraft";
    }

    private static string NormalizeDir(string path) {
        try {
            return Path.GetFullPath(path.Trim()).TrimEnd('\\', '/');
        } catch {
            return path.Trim().TrimEnd('\\', '/');
        }
    }

    private static bool IsUnchangedFile(string src, string dest) {
        try {
            if (!File.Exists(dest)) return false;
            var s = new FileInfo(src);
            var d = new FileInfo(dest);
            return s.Length == d.Length && Math.Abs((s.LastWriteTimeUtc - d.LastWriteTimeUtc).TotalSeconds) <= 2.0;
        } catch {
            return false;
        }
    }

    private static void TryCopyFile(string src, string dest) {
        try {
            if (IsUnchangedFile(src, dest)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(src, dest, overwrite: true);
            File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(src));
        } catch { }
    }

    private static void CopyDirSafe(string src, string dest) {
        try {
            Directory.CreateDirectory(dest);
            foreach (string f in Directory.EnumerateFiles(src)) {
                TryCopyFile(f, Path.Combine(dest, Path.GetFileName(f)));
            }
            foreach (string d in Directory.EnumerateDirectories(src)) {
                CopyDirSafe(d, Path.Combine(dest, Path.GetFileName(d)));
            }
        } catch { }
    }

    private static int CopyDirMissingOnly(string src, string dest) {
        int count = 0;
        try {
            Directory.CreateDirectory(dest);
            foreach (string f in Directory.EnumerateFiles(src)) {
                string target = Path.Combine(dest, Path.GetFileName(f));
                if (!File.Exists(target)) {
                    TryCopyFile(f, target);
                    count++;
                }
            }
        } catch { }
        return count;
    }

    private static string ReadIniKey(string iniPath, string key) {
        try {
            if (!File.Exists(iniPath)) return "";
            string prefix = key + ":";
            foreach (string line in File.ReadAllLines(iniPath, Encoding.UTF8)) {
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                    return line.Substring(prefix.Length).Trim();
                }
            }
        } catch { }
        return "";
    }

    private static void UpdateIniKey(string iniPath, string key, string value) {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
            var lines = File.Exists(iniPath) ? File.ReadAllLines(iniPath, Encoding.UTF8).ToList() : new List<string>();
            string prefix = key + ":";
            bool updated = false;
            for (int i = 0; i < lines.Count; i++) {
                if (lines[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                    lines[i] = prefix + value;
                    updated = true;
                    break;
                }
            }
            if (!updated) lines.Add(prefix + value);
            File.WriteAllLines(iniPath, lines, new UTF8Encoding(false));
        } catch { }
    }
}
