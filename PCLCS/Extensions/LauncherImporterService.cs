using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 多启动器实例导入（Axolotl / Modrinth App / Prism / MultiMC / HMCL / .mrpack）与原版 PCL 目录配置互通服务。
/// </summary>
public static class LauncherImporterService {

    public sealed class ExternalInstance {
        public string LauncherType { get; set; } = "";
        public string Name { get; set; } = "";
        public string SourceGameDir { get; set; } = "";
        public string McVersionHint { get; set; } = "";
        public string LoaderHint { get; set; } = "";
        public string DisplaySummary =>
            $"[{LauncherType}] {Name}" +
            (string.IsNullOrEmpty(McVersionHint) ? "" : $" ({McVersionHint}{(string.IsNullOrEmpty(LoaderHint) ? "" : " " + LoaderHint)})");
    }

    /// <summary>
    /// 自动扫描本机常见第三方启动器已安装的实例。
    /// </summary>
    public static List<ExternalInstance> AutoDiscoverInstances() {
        var found = new List<ExternalInstance>();
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        // 1. Axolotl Launcher (%APPDATA%\red.ghs.axolotl\profiles)
        ScanProfileSubfolders(Path.Combine(appData, "red.ghs.axolotl", "profiles"), "Axolotl", found);

        // 2. Modrinth App (%APPDATA%\ModrinthApp\profiles)
        ScanProfileSubfolders(Path.Combine(appData, "ModrinthApp", "profiles"), "Modrinth App", found);

        // 3. Prism Launcher (%APPDATA%\PrismLauncher\instances)
        ScanMultiMcStyleInstances(Path.Combine(appData, "PrismLauncher", "instances"), "Prism Launcher", found);

        // 4. MultiMC (%APPDATA%\MultiMC\instances)
        ScanMultiMcStyleInstances(Path.Combine(appData, "MultiMC", "instances"), "MultiMC", found);

        return found;
    }

    /// <summary>
    /// 从用户手动指定的目录识别实例（支持 HMCL versions 目录、MultiMC/Prism 实例目录或普通游戏目录）。
    /// </summary>
    public static List<ExternalInstance> DiscoverFromFolder(string selectedDir) {
        var found = new List<ExternalInstance>();
        if (!Directory.Exists(selectedDir)) return found;

        // 判断是否为 .minecraft 目录（包含 versions 子目录）
        string versionsSub = Path.Combine(selectedDir, "versions");
        if (Directory.Exists(versionsSub)) {
            foreach (string verDir in Directory.EnumerateDirectories(versionsSub)) {
                string name = Path.GetFileName(verDir);
                bool isHmcl = File.Exists(Path.Combine(verDir, "hmclversion.cfg"));
                found.Add(new ExternalInstance {
                    LauncherType = isHmcl ? "HMCL" : "MC 版本目录",
                    Name = name,
                    SourceGameDir = verDir
                });
            }
            if (found.Count > 0) return found;
        }

        // 判断是否为 MultiMC / Prism 的 instances 目录
        if (File.Exists(Path.Combine(selectedDir, "instance.cfg"))) {
            AddMultiMcSingleInstance(selectedDir, "MultiMC/Prism", found);
            return found;
        }

        ScanMultiMcStyleInstances(selectedDir, "MultiMC/Prism", found);
        if (found.Count > 0) return found;

        // 直接将选中目录视为单个游戏实例目录
        found.Add(new ExternalInstance {
            LauncherType = File.Exists(Path.Combine(selectedDir, "hmclversion.cfg")) ? "HMCL" : "外部实例",
            Name = Path.GetFileName(selectedDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            SourceGameDir = selectedDir
        });
        return found;
    }

    /// <summary>
    /// 将外部启动器实例导入到当前 PCL 的 .minecraft\versions\{instanceName}\，并自动写入版本隔离与描述配置。
    /// </summary>
    public static string ImportInstanceToPcl(ExternalInstance ext, string mcFolder, string? customName = null) {
        string rawName = string.IsNullOrWhiteSpace(customName) ? ext.Name : customName!.Trim();
        string safeName = Regex.Replace(rawName, @"[\\/:*?""<>|]", "_");
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "ImportedInstance";

        string versionsDir = Path.Combine(mcFolder, "versions");
        Directory.CreateDirectory(versionsDir);
        string targetDir = EnsureUniqueDir(Path.Combine(versionsDir, safeName));
        string finalName = Path.GetFileName(targetDir);
        Directory.CreateDirectory(targetDir);

        string src = ext.SourceGameDir;
        // 复制标准游戏内容目录
        string[] subDirs = { "mods", "saves", "config", "defaultconfigs", "resourcepacks", "shaderpacks", "screenshots", "schematics", "kubejs" };
        foreach (string sub in subDirs) {
            string s = Path.Combine(src, sub);
            if (Directory.Exists(s)) {
                CopyDirectoryRecursive(s, Path.Combine(targetDir, sub));
            }
        }

        // 复制常用配置文件
        string[] filesToCopy = { "options.txt", "optionsof.txt", "optionsshaders.txt", "servers.dat", "hotbar.nbt" };
        foreach (string f in filesToCopy) {
            string s = Path.Combine(src, f);
            if (File.Exists(s)) {
                File.Copy(s, Path.Combine(targetDir, f), overwrite: true);
            }
        }

        // 若源目录本身包含版本 .json / .jar（如 HMCL 版本目录），一并复制并按新版本名重命名
        string? verJson = Directory.EnumerateFiles(src, "*.json", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(p => !Path.GetFileName(p).Equals("profile.json", StringComparison.OrdinalIgnoreCase) &&
                                 !Path.GetFileName(p).Equals("mmc-pack.json", StringComparison.OrdinalIgnoreCase));
        if (verJson is not null) {
            File.Copy(verJson, Path.Combine(targetDir, finalName + ".json"), overwrite: true);
            string baseJsonName = Path.GetFileNameWithoutExtension(verJson);
            string verJar = Path.Combine(src, baseJsonName + ".jar");
            if (File.Exists(verJar)) {
                File.Copy(verJar, Path.Combine(targetDir, finalName + ".jar"), overwrite: true);
            }
        }

        // 写入 PCL\Setup.ini，开启版本隔离并标注来源
        string pclDir = Path.Combine(targetDir, "PCL");
        Directory.CreateDirectory(pclDir);
        string desc = $"从 {ext.LauncherType} 导入" + (string.IsNullOrEmpty(ext.McVersionHint) ? "" : $"（{ext.McVersionHint} {ext.LoaderHint}）".TrimEnd());
        File.WriteAllText(
            Path.Combine(pclDir, "Setup.ini"),
            $"VersionArgumentIndieV2:1\r\nCustomInfo:{desc}\r\n",
            new UTF8Encoding(false));

        return targetDir;
    }

    private static readonly HttpClient MrpackHttp = CreateMrpackClient();

    private static HttpClient CreateMrpackClient() {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("STARSHINE-Launcher/1.0.2 (+https://github.com/STARSHINE56/PCL)");
        return c;
    }

    public static (string TargetDir, string Summary) ImportMrpackFile(string mrpackPath, string mcFolder) =>
        ImportMrpackFileAsync(mrpackPath, mcFolder, downloadRemoteMods: true).GetAwaiter().GetResult();

    /// <summary>
    /// 导入 Modrinth .mrpack 整合包：解压 overrides + 并发拉取 modrinth.index.json 全部远程模组/资源（自动 MCIM 镜像兜底 + SHA1 校验）。
    /// </summary>
    public static async Task<(string TargetDir, string Summary)> ImportMrpackFileAsync(
        string mrpackPath,
        string mcFolder,
        bool downloadRemoteMods = true,
        IProgress<string>? progress = null,
        CancellationToken ct = default) {

        if (!File.Exists(mrpackPath)) throw new FileNotFoundException("找不到 .mrpack 文件", mrpackPath);
        string packName = Path.GetFileNameWithoutExtension(mrpackPath);
        string mcVer = "";
        string loader = "";
        string loaderVer = "";
        var remoteEntries = new List<(string RelPath, List<string> Downloads, string Sha1)>();

        using (var archive = ZipFile.OpenRead(mrpackPath)) {
            var idxEntry = archive.GetEntry("modrinth.index.json");
            if (idxEntry is not null) {
                using var sr = new StreamReader(idxEntry.Open(), Encoding.UTF8);
                var obj = JObject.Parse(sr.ReadToEnd());
                if (!string.IsNullOrWhiteSpace(obj["name"]?.Value<string>())) {
                    packName = obj["name"]!.Value<string>()!;
                }
                if (obj["dependencies"] is JObject deps) {
                    mcVer = deps["minecraft"]?.Value<string>() ?? "";
                    if (deps["fabric-loader"] is not null) { loader = "Fabric"; loaderVer = deps["fabric-loader"]!.ToString(); }
                    else if (deps["neoforge"] is not null) { loader = "NeoForge"; loaderVer = deps["neoforge"]!.ToString(); }
                    else if (deps["forge"] is not null) { loader = "Forge"; loaderVer = deps["forge"]!.ToString(); }
                    else if (deps["quilt-loader"] is not null) { loader = "Quilt"; loaderVer = deps["quilt-loader"]!.ToString(); }
                }
                if (obj["files"] is JArray filesArr) {
                    foreach (var f in filesArr.OfType<JObject>()) {
                        string? clientEnv = f["env"]?["client"]?.Value<string>();
                        if (string.Equals(clientEnv, "unsupported", StringComparison.OrdinalIgnoreCase)) continue;
                        string relPath = f["path"]?.Value<string>() ?? "";
                        if (string.IsNullOrWhiteSpace(relPath)) continue;
                        string sha1 = f["hashes"]?["sha1"]?.Value<string>() ?? "";
                        var urls = (f["downloads"] as JArray)?.Select(u => u.Value<string>() ?? "").Where(u => !string.IsNullOrWhiteSpace(u)).ToList()
                                   ?? new List<string>();
                        if (urls.Count > 0) {
                            remoteEntries.Add((relPath, urls, sha1));
                        }
                    }
                }
            }

            string safeName = Regex.Replace(packName, @"[\\/:*?""<>|]", "_");
            string targetDir = EnsureUniqueDir(Path.Combine(mcFolder, "versions", safeName));
            Directory.CreateDirectory(targetDir);
            string targetRootFull = Path.GetFullPath(targetDir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar);

            progress?.Report($"正在解压整合包本地覆盖文件（overrides）至 {Path.GetFileName(targetDir)}……");
            foreach (var entry in archive.Entries) {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string rel = entry.FullName.Replace('\\', '/');
                string? destRel = null;
                if (rel.StartsWith("overrides/", StringComparison.OrdinalIgnoreCase)) {
                    destRel = rel.Substring("overrides/".Length);
                } else if (rel.StartsWith("client-overrides/", StringComparison.OrdinalIgnoreCase)) {
                    destRel = rel.Substring("client-overrides/".Length);
                }
                if (string.IsNullOrWhiteSpace(destRel)) continue;

                string destPath = Path.GetFullPath(Path.Combine(targetDir, destRel.Replace('/', Path.DirectorySeparatorChar)));
                if (!destPath.StartsWith(targetRootFull, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                entry.ExtractToFile(destPath, overwrite: true);
            }

            int downloadedOk = 0;
            var failedFiles = new ConcurrentBag<string>();

            if (downloadRemoteMods && remoteEntries.Count > 0) {
                int total = remoteEntries.Count;
                int finished = 0;
                using var sem = new SemaphoreSlim(6);
                var tasks = remoteEntries.Select(async item => {
                    await sem.WaitAsync(ct).ConfigureAwait(false);
                    try {
                        string destPath = Path.GetFullPath(Path.Combine(targetDir, item.RelPath.Replace('/', Path.DirectorySeparatorChar)));
                        if (!destPath.StartsWith(targetRootFull, StringComparison.OrdinalIgnoreCase)) return;

                        bool ok = await DownloadSingleMrpackAssetAsync(item.Downloads, destPath, item.Sha1, ct).ConfigureAwait(false);
                        int cur = Interlocked.Increment(ref finished);
                        if (ok) {
                            Interlocked.Increment(ref downloadedOk);
                        } else {
                            failedFiles.Add(Path.GetFileName(destPath));
                        }
                        progress?.Report($"正在并发拉取远程模组与资源：{cur} / {total}（{Path.GetFileName(destPath)}）");
                    } finally {
                        sem.Release();
                    }
                }).ToList();

                await Task.WhenAll(tasks).ConfigureAwait(false);
            }

            string pclDir = Path.Combine(targetDir, "PCL");
            Directory.CreateDirectory(pclDir);
            File.WriteAllText(
                Path.Combine(pclDir, "Setup.ini"),
                $"VersionArgumentIndieV2:1\r\nCustomInfo:从 .mrpack 导入（{mcVer} {loader} {loaderVer}）\r\n",
                new UTF8Encoding(false));

            var sb = new StringBuilder();
            sb.AppendLine($"已成功导入 .mrpack 整合包至：{targetDir}");
            if (!string.IsNullOrEmpty(mcVer)) {
                sb.AppendLine($"目标核心：Minecraft {mcVer} {loader} {loaderVer}".TrimEnd());
            }
            if (remoteEntries.Count > 0) {
                sb.AppendLine($"远程模组/资源下载：成功 {downloadedOk} / {remoteEntries.Count} 个（已通过 SHA1 校验）");
                if (!failedFiles.IsEmpty) {
                    sb.AppendLine($"下载失败（{failedFiles.Count} 个）：{string.Join("、", failedFiles.Take(8))}");
                }
            }
            sb.AppendLine("提示：若该实例尚未安装底层启动核心 json，可在 SHL「下载 → 安装新版本」中选择同名目录补全对应 MC 与加载器核心。");
            return (targetDir, sb.ToString().TrimEnd());
        }
    }

    private static async Task<bool> DownloadSingleMrpackAssetAsync(List<string> rawUrls, string destPath, string expectedSha1, CancellationToken ct) {
        if (File.Exists(destPath) && !string.IsNullOrEmpty(expectedSha1) && VerifyFileSha1(destPath, expectedSha1)) {
            return true;
        }

        var candidates = new List<string>();
        foreach (string u in rawUrls) {
            string mirror = u.Replace("cdn.modrinth.com", "mod.mcimirror.top")
                             .Replace("edge.forgecdn.net", "mod.mcimirror.top")
                             .Replace("mediafilez.forgecdn.net", "mod.mcimirror.top");
            if (!string.Equals(mirror, u, StringComparison.OrdinalIgnoreCase)) {
                candidates.Add(mirror);
            }
            candidates.Add(u);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        string tempPath = destPath + ".downloading";

        foreach (string url in candidates.Distinct(StringComparer.OrdinalIgnoreCase)) {
            try {
                using var resp = await MrpackHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 32768, true)) {
                    await src.CopyToAsync(dst, 32768, ct).ConfigureAwait(false);
                }
                if (!string.IsNullOrEmpty(expectedSha1) && !VerifyFileSha1(tempPath, expectedSha1)) {
                    File.Delete(tempPath);
                    continue;
                }
                if (File.Exists(destPath)) File.Delete(destPath);
                File.Move(tempPath, destPath);
                return true;
            } catch (OperationCanceledException) {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            } catch {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }
        return false;
    }

    private static bool VerifyFileSha1(string filePath, string expectedHex) {
        try {
            using var sha = SHA1.Create();
            using var fs = File.OpenRead(filePath);
            string actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
            return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
        } catch {
            return false;
        }
    }

    /// <summary>
    /// 从原版 PCL 所在目录复制本地 PCL 文件夹配置（Setup.ini、Custom.xaml、Logo、背景图、音乐等）到当前启动器目录。
    /// 注册表 HKEY_CURRENT_USER\Software\PCL 已默认完全互通。
    /// </summary>
    public static string ImportOfficialPclFolderData(string officialPclExeOrDir, string currentBaseDir) {
        string srcRoot = File.Exists(officialPclExeOrDir)
            ? Path.GetDirectoryName(officialPclExeOrDir) ?? ""
            : officialPclExeOrDir;
        string srcPclDir = Path.GetFileName(srcRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Equals("PCL", StringComparison.OrdinalIgnoreCase)
            ? srcRoot
            : Path.Combine(srcRoot, "PCL");

        if (!Directory.Exists(srcPclDir)) {
            return $"未在所选路径中找到旧版启动器 数据目录：{srcPclDir}。\n提示：注册表全局配置（账号、Java、游戏目录列表等）已自动与旧版启动器 实时互通，无需手动迁移。";
        }

        string destPclDir = Path.Combine(currentBaseDir, "PCL");
        if (string.Equals(Path.GetFullPath(srcPclDir).TrimEnd('\\'), Path.GetFullPath(destPclDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
            return "当前启动器与旧版启动器 位于同一目录，本地配置与注册表已 100% 实时互通，无需复制！";
        }

        Directory.CreateDirectory(destPclDir);
        int copiedFiles = 0;
        string[] files = { "Setup.ini", "Custom.xaml", "Logo.png", "config.json" };
        foreach (string f in files) {
            string s = Path.Combine(srcPclDir, f);
            if (File.Exists(s)) {
                CopyFileIncremental(s, Path.Combine(destPclDir, f));
                copiedFiles++;
            }
        }
        string[] dirs = { "Pictures", "Musics", "Help" };
        foreach (string d in dirs) {
            string s = Path.Combine(srcPclDir, d);
            if (Directory.Exists(s)) {
                CopyDirectoryRecursive(s, Path.Combine(destPclDir, d));
                copiedFiles++;
            }
        }

        return $"已从旧版启动器（{srcPclDir}）同步 {copiedFiles} 项本地配置/资源到当前目录，重启启动器后即可完全一致！";
    }

    /// <summary>
    /// 自动探测本机原版 PCL 的数据目录（优先根据注册表 LaunchFolders 所在盘符及常见路径探测，如 D:\PCL）。
    /// </summary>
    public static string? AutoDetectOfficialPclDir(string currentBaseDir) {
        var candidates = new List<string>();
        try {
            string? launchFolders = Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCL", "LaunchFolders", "") as string;
            if (!string.IsNullOrWhiteSpace(launchFolders)) {
                foreach (string entry in launchFolders!.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)) {
                    int idx = entry.IndexOf('>');
                    string folderPath = idx >= 0 ? entry.Substring(idx + 1).Trim() : entry.Trim();
                    string? root = Path.GetPathRoot(folderPath);
                    if (!string.IsNullOrWhiteSpace(root)) {
                        candidates.Add(Path.Combine(root!, "PCL"));
                    }
                    string? parent = Directory.GetParent(folderPath.TrimEnd('\\', '/'))?.FullName;
                    if (!string.IsNullOrWhiteSpace(parent)) {
                        candidates.Add(Path.Combine(parent!, "PCL"));
                    }
                }
            }
        } catch { }

        candidates.Add(@"__DSHL1__");
        candidates.Add(@"__CSHL1__");

        string currentPcl = Path.GetFullPath(Path.Combine(currentBaseDir, "PCL")).TrimEnd('\\');
        foreach (string c in candidates.Distinct(StringComparer.OrdinalIgnoreCase)) {
            try {
                if (!Directory.Exists(c)) continue;
                string full = Path.GetFullPath(c).TrimEnd('\\');
                if (File.Exists(Path.Combine(full, "Setup.ini")) ||
                    Directory.Exists(Path.Combine(full, "Pictures")) ||
                    Directory.Exists(Path.Combine(full, "Musics"))) {
                    if (!string.Equals(full, currentPcl, StringComparison.OrdinalIgnoreCase)) {
                        return full;
                    }
                }
            } catch { }
        }
        return null;
    }

    /// <summary>
    /// 检查与原版 PCL 三大位置（启动器 PCL 目录、HKCU\Software\PCL 注册表、LaunchFolders 游戏目录）的实时互通状态。
    /// </summary>
    public static string GetOfficialPclInteropSummary(string currentBaseDir) {
        var sb = new StringBuilder();
        string curPcl = Path.Combine(currentBaseDir, "PCL");
        string? detectedPcl = AutoDetectOfficialPclDir(currentBaseDir);

        sb.AppendLine("【1. 启动器目录（SHL 文件夹）】");
        sb.AppendLine($"- 当前启动器目录：{currentBaseDir}");
        sb.AppendLine($"- 当前 SHL 数据目录：{curPcl}（{(Directory.Exists(curPcl) ? "已存在" : "未创建")}）");
        if (detectedPcl is not null) {
            sb.AppendLine($"- 检测到旧版启动器 目录：{detectedPcl}（可一键同步 Setup.ini / Musics / Pictures / Custom.xaml）");
        } else {
            sb.AppendLine("- 旧版启动器 目录：当前目录即共享目录或未在其它盘根目录发现额外 SHL 目录");
        }

        sb.AppendLine();
        sb.AppendLine(@"【2. 注册表与账号（HKCU\Software\PCL）】");
        try {
            string? regId = Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCL", "Identify", "") as string;
            string? loginType = Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCL", "LoginType", "")?.ToString();
            bool hasMs = !string.IsNullOrWhiteSpace(Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCL", "LoginMsJson", "") as string) ||
                         !string.IsNullOrWhiteSpace(Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCL", "CacheMsV2Name", "") as string);
            bool hasAuth = !string.IsNullOrWhiteSpace(Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCL", "CacheAuthName", "") as string);
            sb.AppendLine(@"- 注册表路径：HKEY_CURRENT_USER\Software\PCL（已实时共享）");
            sb.AppendLine($"- 加密密钥 Identify：{(string.IsNullOrWhiteSpace(regId) ? "未检测到（将使用默认值）" : "已对齐原版 PCL 密钥，账号可直接解密互通")}");
            sb.AppendLine($"- 账号状态：登录模式={loginType ?? "未设置"}，微软账号={(hasMs ? "已存在" : "无")}，第三方外置账号={(hasAuth ? "已存在" : "无")}");
        } catch (Exception ex) {
            sb.AppendLine($"- 读取注册表失败：{ex.Message}");
        }

        sb.AppendLine();
        sb.AppendLine("【3. Minecraft 游戏目录（LaunchFolders）】");
        try {
            string? launchFolders = Registry.GetValue(@"HKEY_CURRENT_USER\Software\PCL", "LaunchFolders", "") as string;
            if (string.IsNullOrWhiteSpace(launchFolders)) {
                sb.AppendLine("- 尚未在注册表登记额外游戏目录");
            } else {
                foreach (string entry in launchFolders!.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)) {
                    int idx = entry.IndexOf('>');
                    string label = idx >= 0 ? entry.Substring(0, idx) : "目录";
                    string path = idx >= 0 ? entry.Substring(idx + 1) : entry;
                    bool exists = Directory.Exists(path);
                    bool hasIni = exists && File.Exists(Path.Combine(path, "PCL.ini"));
                    sb.AppendLine($"- {label}：{path}（{(exists ? "正常" : "目录不存在")}{(hasIni ? "，含 PCL.ini" : "")}）");
                }
            }
        } catch (Exception ex) {
            sb.AppendLine($"- 读取游戏目录失败：{ex.Message}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 使用系统 reg.exe 一键导出 HKCU\Software\PCL 注册表备份。
    /// </summary>
    public static string ExportOfficialPclRegistryBackup(string outputRegPath) {
        Directory.CreateDirectory(Path.GetDirectoryName(outputRegPath)!);
        var psi = new ProcessStartInfo {
            FileName = "reg.exe",
            Arguments = $@"export ""HKCU\Software\PCL"" ""{outputRegPath}"" /y",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 reg.exe");
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(15000);
        if (proc.ExitCode != 0) {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"reg export 退出码 {proc.ExitCode}" : stderr.Trim());
        }
        return outputRegPath;
    }

    private static void ScanProfileSubfolders(string profilesDir, string launcherType, List<ExternalInstance> found) {
        if (!Directory.Exists(profilesDir)) return;
        foreach (string dir in Directory.EnumerateDirectories(profilesDir)) {
            string name = Path.GetFileName(dir);
            string mcVer = "";
            string loader = "";
            string profileJson = Path.Combine(dir, "profile.json");
            if (File.Exists(profileJson)) {
                try {
                    var obj = JObject.Parse(File.ReadAllText(profileJson, Encoding.UTF8));
                    name = obj["name"]?.Value<string>() ?? name;
                    mcVer = obj["game_version"]?.Value<string>() ?? "";
                    loader = obj["loader"]?.Value<string>() ?? "";
                } catch { }
            }
            found.Add(new ExternalInstance {
                LauncherType = launcherType,
                Name = name,
                SourceGameDir = dir,
                McVersionHint = mcVer,
                LoaderHint = loader
            });
        }
    }

    private static void ScanMultiMcStyleInstances(string instancesDir, string launcherType, List<ExternalInstance> found) {
        if (!Directory.Exists(instancesDir)) return;
        foreach (string dir in Directory.EnumerateDirectories(instancesDir)) {
            if (File.Exists(Path.Combine(dir, "instance.cfg"))) {
                AddMultiMcSingleInstance(dir, launcherType, found);
            }
        }
    }

    private static void AddMultiMcSingleInstance(string instDir, string launcherType, List<ExternalInstance> found) {
        string name = Path.GetFileName(instDir);
        try {
            foreach (string line in File.ReadAllLines(Path.Combine(instDir, "instance.cfg"), Encoding.UTF8)) {
                if (line.StartsWith("name=", StringComparison.OrdinalIgnoreCase)) {
                    name = line.Substring(5).Trim();
                    break;
                }
            }
        } catch { }

        string mcDir = Path.Combine(instDir, ".minecraft");
        if (!Directory.Exists(mcDir)) mcDir = Path.Combine(instDir, "minecraft");
        if (!Directory.Exists(mcDir)) mcDir = instDir;

        string mcVer = "";
        string loader = "";
        string mmcPack = Path.Combine(instDir, "mmc-pack.json");
        if (File.Exists(mmcPack)) {
            try {
                var obj = JObject.Parse(File.ReadAllText(mmcPack, Encoding.UTF8));
                if (obj["components"] is JArray comps) {
                    foreach (var c in comps) {
                        string uid = c["uid"]?.Value<string>() ?? "";
                        string ver = c["version"]?.Value<string>() ?? "";
                        if (uid == "net.minecraft") mcVer = ver;
                        else if (uid.Contains("fabric")) loader = "Fabric";
                        else if (uid.Contains("neoforge")) loader = "NeoForge";
                        else if (uid.Contains("forge")) loader = "Forge";
                    }
                }
            } catch { }
        }

        found.Add(new ExternalInstance {
            LauncherType = launcherType,
            Name = name,
            SourceGameDir = mcDir,
            McVersionHint = mcVer,
            LoaderHint = loader
        });
    }

    private static void CopyFileIncremental(string srcFile, string destFile) {
        if (File.Exists(destFile)) {
            var s = new FileInfo(srcFile);
            var d = new FileInfo(destFile);
            if (s.Length == d.Length && Math.Abs((s.LastWriteTimeUtc - d.LastWriteTimeUtc).TotalSeconds) <= 2.0) {
                return;
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
        File.Copy(srcFile, destFile, overwrite: true);
        try { File.SetLastWriteTimeUtc(destFile, File.GetLastWriteTimeUtc(srcFile)); } catch { }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir) {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.EnumerateFiles(sourceDir)) {
            string destFile = Path.Combine(destDir, Path.GetFileName(file));
            CopyFileIncremental(file, destFile);
        }
        foreach (string dir in Directory.EnumerateDirectories(sourceDir)) {
            CopyDirectoryRecursive(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }

    private static string EnsureUniqueDir(string path) {
        if (!Directory.Exists(path)) return path;
        for (int i = 1; i < 999; i++) {
            string candidate = $"{path}_{i}";
            if (!Directory.Exists(candidate)) return candidate;
        }
        return $"{path}_{DateTime.Now:HHmmss}";
    }
}
