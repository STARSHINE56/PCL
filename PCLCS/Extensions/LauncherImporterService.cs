using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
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

    /// <summary>
    /// 导入 Modrinth .mrpack 整合包的 overrides 内容并生成 PCL 实例目录。
    /// </summary>
    public static (string TargetDir, string Summary) ImportMrpackFile(string mrpackPath, string mcFolder) {
        if (!File.Exists(mrpackPath)) throw new FileNotFoundException("找不到 .mrpack 文件", mrpackPath);
        string packName = Path.GetFileNameWithoutExtension(mrpackPath);
        string mcVer = "";
        string loader = "";
        int remoteFiles = 0;

        using var archive = ZipFile.OpenRead(mrpackPath);
        var idxEntry = archive.GetEntry("modrinth.index.json");
        if (idxEntry is not null) {
            using var sr = new StreamReader(idxEntry.Open(), Encoding.UTF8);
            var obj = JObject.Parse(sr.ReadToEnd());
            if (!string.IsNullOrWhiteSpace(obj["name"]?.Value<string>())) {
                packName = obj["name"]!.Value<string>()!;
            }
            var deps = obj["dependencies"] as JObject;
            if (deps is not null) {
                mcVer = deps["minecraft"]?.Value<string>() ?? "";
                if (deps["fabric-loader"] is not null) loader = "Fabric";
                else if (deps["neoforge"] is not null) loader = "NeoForge";
                else if (deps["forge"] is not null) loader = "Forge";
                else if (deps["quilt-loader"] is not null) loader = "Quilt";
            }
            remoteFiles = (obj["files"] as JArray)?.Count ?? 0;
        }

        string safeName = Regex.Replace(packName, @"[\\/:*?""<>|]", "_");
        string targetDir = EnsureUniqueDir(Path.Combine(mcFolder, "versions", safeName));
        Directory.CreateDirectory(targetDir);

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

            string destPath = Path.Combine(targetDir, destRel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            entry.ExtractToFile(destPath, overwrite: true);
        }

        string pclDir = Path.Combine(targetDir, "PCL");
        Directory.CreateDirectory(pclDir);
        File.WriteAllText(
            Path.Combine(pclDir, "Setup.ini"),
            $"VersionArgumentIndieV2:1\r\nCustomInfo:从 .mrpack 导入（{mcVer} {loader}）\r\n",
            new UTF8Encoding(false));

        string summary = $"已解压 .mrpack 覆盖文件至：{targetDir}" +
                         (string.IsNullOrEmpty(mcVer) ? "" : $"\n目标核心：Minecraft {mcVer} {loader}") +
                         (remoteFiles > 0 ? $"\n提示：该整合包清单包含 {remoteFiles} 个远程模组，若需自动拉取完整核心请在 PCL 下载页补全对应 MC 与加载器版本。" : "");
        return (targetDir, summary);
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
            return $"未在所选路径中找到原版 PCL 数据目录：{srcPclDir}。\n提示：注册表全局配置（账号、Java、游戏目录列表等）已自动与原版 PCL 实时互通，无需手动迁移。";
        }

        string destPclDir = Path.Combine(currentBaseDir, "PCL");
        if (string.Equals(Path.GetFullPath(srcPclDir).TrimEnd('\\'), Path.GetFullPath(destPclDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
            return "当前启动器与原版 PCL 位于同一目录，本地配置与注册表已 100% 实时互通，无需复制！";
        }

        Directory.CreateDirectory(destPclDir);
        int copiedFiles = 0;
        string[] files = { "Setup.ini", "Custom.xaml", "Logo.png", "config.json" };
        foreach (string f in files) {
            string s = Path.Combine(srcPclDir, f);
            if (File.Exists(s)) {
                File.Copy(s, Path.Combine(destPclDir, f), overwrite: true);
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

        return $"已从原版 PCL 同步 {copiedFiles} 项本地配置/资源到当前目录，重启启动器后即可完全一致！";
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

    private static void CopyDirectoryRecursive(string sourceDir, string destDir) {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.EnumerateFiles(sourceDir)) {
            string destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: true);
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
