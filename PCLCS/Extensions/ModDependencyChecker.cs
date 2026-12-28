using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PCLCS;

/// <summary>
/// 大整合包模组依赖、重复安装与显式冲突预检器：
/// 支持 Fabric (fabric.mod.json + Jar-in-Jar)、Quilt (quilt.mod.json)、Forge / NeoForge (neoforge.mods.toml / mods.toml / JarJar / mcmod.info)。
/// </summary>
public static class ModDependencyChecker {

    private static readonly HashSet<string> BuiltinProvidedIds = new(StringComparer.OrdinalIgnoreCase) {
        "minecraft", "java", "forge", "neoforge", "fml", "fabricloader", "fabric-loader",
        "fabric", "fabric-api", "quilt_loader", "quilt_base", "mixinextras"
    };

    public enum IssueSeverity {
        Error,
        Warning
    }

    public enum IssueKind {
        DuplicateMod,
        MissingDependency,
        ConflictOrBreak,
        LoaderMismatch
    }

    public sealed class ModMeta {
        public string FilePath { get; set; } = "";
        public string FileName { get; set; } = "";
        public string ModId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Version { get; set; } = "";
        public string Loader { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public List<string> ProvidedIds { get; set; } = new();
        public List<(string DepId, string VersionRange)> RequiredDeps { get; set; } = new();
        public List<string> ConflictIds { get; set; } = new();
    }

    public sealed class DiagnosticIssue {
        public IssueSeverity Severity { get; set; }
        public IssueKind Kind { get; set; }
        public string Title { get; set; } = "";
        public string Detail { get; set; } = "";
        public string? SuggestedDisableFilePath { get; set; }
        public string BadgeText => Kind switch {
            IssueKind.DuplicateMod => "重复安装",
            IssueKind.MissingDependency => "缺失前置",
            IssueKind.ConflictOrBreak => "显式冲突",
            IssueKind.LoaderMismatch => "加载器不匹配",
            _ => "提示"
        };
    }

    public sealed class ScanSummary {
        public List<ModMeta> AllMods { get; set; } = new();
        public List<DiagnosticIssue> Issues { get; set; } = new();
        public int EnabledCount => AllMods.Count(m => m.Enabled);
        public int DisabledCount => AllMods.Count(m => !m.Enabled);
        public int EmbeddedProvidedCount { get; set; }
    }

    public static async Task<ScanSummary> AnalyzeModsAsync(string instanceIndieDir, string instanceLoaderHint = "") {
        return await Task.Run(() => AnalyzeMods(instanceIndieDir, instanceLoaderHint)).ConfigureAwait(false);
    }

    public static ScanSummary AnalyzeMods(string instanceIndieDir, string instanceLoaderHint = "") {
        var summary = new ScanSummary();
        string modsDir = Path.Combine(instanceIndieDir, "mods");
        if (!Directory.Exists(modsDir)) return summary;

        var files = Directory.EnumerateFiles(modsDir)
            .Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                        f.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var bag = new ConcurrentBag<(ModMeta Meta, HashSet<string> EmbeddedIds)>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, file => {
            var parsed = ParseSingleModFile(file);
            bag.Add(parsed);
        });

        var allMetas = bag.Select(x => x.Meta).OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        summary.AllMods = allMetas;

        var activeMods = allMetas.Where(m => m.Enabled).ToList();
        var providedSet = new HashSet<string>(BuiltinProvidedIds, StringComparer.OrdinalIgnoreCase);

        // 若实例本身装有 Fabric API / Quilted Fabric API，自动视作提供 fabric-* 子模块通用集
        bool hasFabricApi = false;
        foreach (var item in bag) {
            if (!item.Meta.Enabled) continue;
            if (!string.IsNullOrWhiteSpace(item.Meta.ModId)) providedSet.Add(NormalizeModId(item.Meta.ModId));
            foreach (string pid in item.Meta.ProvidedIds) providedSet.Add(NormalizeModId(pid));
            foreach (string eid in item.EmbeddedIds) providedSet.Add(NormalizeModId(eid));
            if (item.Meta.ModId.Equals("fabric-api", StringComparison.OrdinalIgnoreCase) ||
                item.Meta.ModId.Equals("fabric", StringComparison.OrdinalIgnoreCase) ||
                item.Meta.ModId.Equals("qfapi", StringComparison.OrdinalIgnoreCase) ||
                item.Meta.ModId.Equals("forgified-fabric-api", StringComparison.OrdinalIgnoreCase) ||
                item.Meta.ModId.Equals("connector", StringComparison.OrdinalIgnoreCase)) {
                hasFabricApi = true;
            }
        }
        summary.EmbeddedProvidedCount = bag.Where(b => b.Meta.Enabled).Sum(b => b.EmbeddedIds.Count);

        // 1. 检测重复安装的顶层 Mod ID
        var byModId = activeMods
            .Where(m => !string.IsNullOrWhiteSpace(m.ModId))
            .GroupBy(m => NormalizeModId(m.ModId), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);

        foreach (var grp in byModId) {
            var ordered = grp.OrderBy(m => m.Version, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(m => File.GetLastWriteTimeUtc(m.FilePath))
                             .ToList();
            var older = ordered.First();
            string fileList = string.Join("、", ordered.Select(m => $"{m.FileName} (v{m.Version})"));
            summary.Issues.Add(new DiagnosticIssue {
                Severity = IssueSeverity.Error,
                Kind = IssueKind.DuplicateMod,
                Title = $"发现重复模组 ID：{grp.Key}（共 {ordered.Count} 个文件）",
                Detail = $"同时启用了：{fileList}。可一键禁用较旧副本「{older.FileName}」。",
                SuggestedDisableFilePath = older.FilePath
            });
        }

        string normInstLoader = (instanceLoaderHint ?? "").Trim().ToLowerInvariant();
        bool hasConnector = providedSet.Contains("connector") || providedSet.Contains("sinytra_connector");

        // 2. 检测缺失前置、显式冲突与加载器不匹配
        foreach (var mod in activeMods) {
            // 加载器不匹配检查（若未安装 Sinytra Connector，在 Forge/NeoForge 中混入纯 Fabric 模组，或在 Fabric 中混入纯 Forge/NeoForge 模组）
            if (!string.IsNullOrEmpty(normInstLoader) && !string.IsNullOrEmpty(mod.Loader)) {
                if ((normInstLoader == "forge" || normInstLoader == "neoforge") &&
                    mod.Loader == "Fabric" && !hasConnector) {
                    summary.Issues.Add(new DiagnosticIssue {
                        Severity = IssueSeverity.Warning,
                        Kind = IssueKind.LoaderMismatch,
                        Title = $"{mod.DisplayName}（{mod.FileName}）为 Fabric 模组",
                        Detail = $"当前实例加载器为 {instanceLoaderHint}，且未检测到 Sinytra Connector，启动时将被忽略或报错。",
                        SuggestedDisableFilePath = mod.FilePath
                    });
                } else if (normInstLoader == "fabric" && (mod.Loader == "Forge" || mod.Loader == "NeoForge")) {
                    summary.Issues.Add(new DiagnosticIssue {
                        Severity = IssueSeverity.Warning,
                        Kind = IssueKind.LoaderMismatch,
                        Title = $"{mod.DisplayName}（{mod.FileName}）为 {mod.Loader} 模组",
                        Detail = "当前实例加载器为 Fabric，无法直接加载 Forge/NeoForge 模组。",
                        SuggestedDisableFilePath = mod.FilePath
                    });
                }
            }

            // 缺失前置检查
            foreach (var (depId, verRange) in mod.RequiredDeps) {
                string normDep = NormalizeModId(depId);
                if (string.IsNullOrWhiteSpace(normDep) || BuiltinProvidedIds.Contains(normDep)) continue;
                if (hasFabricApi && normDep.StartsWith("fabric-", StringComparison.OrdinalIgnoreCase)) continue;

                if (!providedSet.Contains(normDep)) {
                    string rangeNote = string.IsNullOrWhiteSpace(verRange) || verRange == "*" ? "" : $"（需要版本：{verRange}）";
                    summary.Issues.Add(new DiagnosticIssue {
                        Severity = IssueSeverity.Error,
                        Kind = IssueKind.MissingDependency,
                        Title = $"{mod.DisplayName} 缺少必需前置：{depId}{rangeNote}",
                        Detail = $"来源文件：{mod.FileName}。请前往 Mod 下载页搜索并安装「{depId}」，或暂时禁用该模组。",
                        SuggestedDisableFilePath = mod.FilePath
                    });
                }
            }

            // 显式冲突 (breaks / conflicts)
            foreach (string confId in mod.ConflictIds) {
                string normConf = NormalizeModId(confId);
                if (string.IsNullOrWhiteSpace(normConf) || BuiltinProvidedIds.Contains(normConf)) continue;
                if (providedSet.Contains(normConf)) {
                    summary.Issues.Add(new DiagnosticIssue {
                        Severity = IssueSeverity.Error,
                        Kind = IssueKind.ConflictOrBreak,
                        Title = $"{mod.DisplayName} 与已安装模组「{confId}」存在冲突",
                        Detail = $"模组 {mod.FileName} 在清单中声明与 {confId} 不兼容（breaks/conflicts）。",
                        SuggestedDisableFilePath = mod.FilePath
                    });
                }
            }
        }

        summary.Issues = summary.Issues
            .OrderBy(i => i.Severity)
            .ThenBy(i => i.Kind)
            .ToList();
        return summary;
    }

    private static (ModMeta Meta, HashSet<string> EmbeddedIds) ParseSingleModFile(string filePath) {
        bool enabled = filePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
        string fileName = Path.GetFileName(filePath);
        string fallbackName = Regex.Replace(fileName, @"\.jar(\.disabled)?$", "", RegexOptions.IgnoreCase);
        var meta = new ModMeta {
            FilePath = filePath,
            FileName = fileName,
            DisplayName = fallbackName,
            Enabled = enabled
        };
        var embedded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try {
            using var zip = ZipFile.OpenRead(filePath);
            ParseZipArchiveModMeta(zip, meta, embedded, isRoot: true);
        } catch { }

        return (meta, embedded);
    }

    private static void ParseZipArchiveModMeta(ZipArchive zip, ModMeta meta, HashSet<string> embedded, bool isRoot) {
        // 1. Fabric (fabric.mod.json)
        var fabricEntry = zip.GetEntry("fabric.mod.json");
        if (fabricEntry is not null) {
            try {
                using var sr = new StreamReader(fabricEntry.Open(), Encoding.UTF8);
                var obj = JObject.Parse(sr.ReadToEnd());
                string id = obj["id"]?.Value<string>() ?? "";
                if (isRoot) {
                    meta.ModId = id;
                    meta.DisplayName = obj["name"]?.Value<string>() ?? (string.IsNullOrEmpty(id) ? meta.DisplayName : id);
                    meta.Version = obj["version"]?.Value<string>() ?? "";
                    meta.Loader = "Fabric";

                    if (obj["provides"] is JArray provArr) {
                        foreach (var p in provArr) {
                            string? pid = p.Type == JTokenType.String ? p.Value<string>() : p["id"]?.Value<string>();
                            if (!string.IsNullOrWhiteSpace(pid)) meta.ProvidedIds.Add(pid!);
                        }
                    }
                    if (obj["depends"] is JObject depsObj) {
                        foreach (var prop in depsObj.Properties()) {
                            string range = prop.Value.Type == JTokenType.Array
                                ? string.Join(" || ", prop.Value.Select(v => v.ToString()))
                                : prop.Value.ToString();
                            meta.RequiredDeps.Add((prop.Name, range));
                        }
                    }
                    if (obj["breaks"] is JObject breaksObj) {
                        foreach (var prop in breaksObj.Properties()) {
                            meta.ConflictIds.Add(prop.Name);
                        }
                    }
                } else if (!string.IsNullOrWhiteSpace(id)) {
                    embedded.Add(id);
                    if (obj["provides"] is JArray provArr) {
                        foreach (var p in provArr) {
                            string? pid = p.Type == JTokenType.String ? p.Value<string>() : p["id"]?.Value<string>();
                            if (!string.IsNullOrWhiteSpace(pid)) embedded.Add(pid!);
                        }
                    }
                }

                // 递归扫描内嵌 Jar-in-Jar
                if (obj["jars"] is JArray jarsArr) {
                    foreach (var j in jarsArr) {
                        string? nestedPath = j["file"]?.Value<string>();
                        if (string.IsNullOrWhiteSpace(nestedPath)) continue;
                        var nestedEntry = zip.GetEntry(nestedPath!);
                        if (nestedEntry is not null) {
                            TryScanNestedJar(nestedEntry, embedded);
                        }
                    }
                }
            } catch { }
            if (isRoot && !string.IsNullOrEmpty(meta.ModId)) return;
        }

        // 2. Quilt (quilt.mod.json)
        var quiltEntry = zip.GetEntry("quilt.mod.json");
        if (quiltEntry is not null) {
            try {
                using var sr = new StreamReader(quiltEntry.Open(), Encoding.UTF8);
                var obj = JObject.Parse(sr.ReadToEnd());
                var ql = obj["quilt_loader"] as JObject;
                string id = ql?["id"]?.Value<string>() ?? "";
                if (isRoot) {
                    meta.ModId = id;
                    meta.DisplayName = ql?["metadata"]?["name"]?.Value<string>() ?? (string.IsNullOrEmpty(id) ? meta.DisplayName : id);
                    meta.Version = ql?["version"]?.Value<string>() ?? "";
                    meta.Loader = "Quilt";
                    if (ql?["depends"] is JArray qDeps) {
                        foreach (var d in qDeps) {
                            if (d.Type == JTokenType.String) {
                                meta.RequiredDeps.Add((d.Value<string>()!, "*"));
                            } else if (d is JObject dobj) {
                                bool unless = dobj["unless"] is not null;
                                bool optional = dobj["optional"]?.Value<bool>() ?? false;
                                string? did = dobj["id"]?.Value<string>();
                                if (!optional && !unless && !string.IsNullOrWhiteSpace(did)) {
                                    meta.RequiredDeps.Add((did!, dobj["versions"]?.ToString() ?? "*"));
                                }
                            }
                        }
                    }
                } else if (!string.IsNullOrWhiteSpace(id)) {
                    embedded.Add(id);
                }
            } catch { }
            if (isRoot && !string.IsNullOrEmpty(meta.ModId)) return;
        }

        // 3. NeoForge / Forge (META-INF/neoforge.mods.toml or META-INF/mods.toml)
        bool isNeo = zip.GetEntry("META-INF/neoforge.mods.toml") is not null;
        var tomlEntry = zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml");
        if (tomlEntry is not null) {
            try {
                using var sr = new StreamReader(tomlEntry.Open(), Encoding.UTF8);
                string toml = sr.ReadToEnd();
                ParseForgeToml(toml, isNeo ? "NeoForge" : "Forge", meta, embedded, isRoot);
            } catch { }
        }

        // 扫描 Forge/NeoForge JarJar 内嵌依赖清单 (META-INF/jarjar/metadata.json)
        var jarJarMeta = zip.GetEntry("META-INF/jarjar/metadata.json");
        if (jarJarMeta is not null) {
            try {
                using var sr = new StreamReader(jarJarMeta.Open(), Encoding.UTF8);
                var obj = JObject.Parse(sr.ReadToEnd());
                if (obj["jars"] is JArray jars) {
                    foreach (var j in jars) {
                        string? artifact = j["identifier"]?["artifact"]?.Value<string>();
                        if (!string.IsNullOrWhiteSpace(artifact)) embedded.Add(artifact!);
                        string? path = j["path"]?.Value<string>();
                        if (!string.IsNullOrWhiteSpace(path)) {
                            var nested = zip.GetEntry(path!);
                            if (nested is not null) TryScanNestedJar(nested, embedded);
                        }
                    }
                }
            } catch { }
        }

        // 4. Legacy Forge 1.12.2 (mcmod.info)
        if (isRoot && string.IsNullOrEmpty(meta.ModId)) {
            var mcmod = zip.GetEntry("mcmod.info");
            if (mcmod is not null) {
                try {
                    using var sr = new StreamReader(mcmod.Open(), Encoding.UTF8);
                    var token = JToken.Parse(sr.ReadToEnd());
                    var arr = token as JArray ?? token["modList"] as JArray;
                    var first = arr?.FirstOrDefault() as JObject;
                    if (first is not null) {
                        meta.ModId = first["modid"]?.Value<string>() ?? "";
                        meta.DisplayName = first["name"]?.Value<string>() ?? meta.DisplayName;
                        meta.Version = first["version"]?.Value<string>() ?? "";
                        meta.Loader = "Forge";
                    }
                } catch { }
            }
        }
    }

    private static void TryScanNestedJar(ZipArchiveEntry nestedEntry, HashSet<string> embedded) {
        try {
            if (nestedEntry.Length > 25 * 1024 * 1024) return;
            using var ms = new MemoryStream();
            using (var es = nestedEntry.Open()) {
                es.CopyTo(ms);
            }
            ms.Position = 0;
            using var subZip = new ZipArchive(ms, ZipArchiveMode.Read);
            var dummy = new ModMeta();
            ParseZipArchiveModMeta(subZip, dummy, embedded, isRoot: false);
        } catch { }
    }

    private static void ParseForgeToml(string toml, string loaderName, ModMeta meta, HashSet<string> embedded, bool isRoot) {
        // 清理整行注释
        var cleanLines = toml.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
            .Select(l => {
                int hash = l.IndexOf('#');
                return hash >= 0 && !l.Substring(0, hash).Contains('"') ? l.Substring(0, hash) : l;
            })
            .ToList();
        string text = string.Join("\n", cleanLines);

        // 提取 [[mods]] 块
        var sectionRegex = new Regex(@"^\s*\[\[([a-zA-Z0-9_.\-""']+)\]\]\s*$", RegexOptions.Multiline);
        var matches = sectionRegex.Matches(text);
        for (int i = 0; i < matches.Count; i++) {
            string header = matches[i].Groups[1].Value.Trim();
            int start = matches[i].Index + matches[i].Length;
            int end = (i + 1 < matches.Count) ? matches[i + 1].Index : text.Length;
            string block = text.Substring(start, end - start);

            if (header.Equals("mods", StringComparison.OrdinalIgnoreCase)) {
                string modId = MatchTomlString(block, "modId");
                string disp = MatchTomlString(block, "displayName");
                string ver = MatchTomlString(block, "version");
                if (ver == "${file.jarVersion}") ver = "";
                if (isRoot) {
                    if (string.IsNullOrEmpty(meta.ModId)) {
                        meta.ModId = modId;
                        if (!string.IsNullOrWhiteSpace(disp)) meta.DisplayName = disp;
                        meta.Version = ver;
                        meta.Loader = loaderName;
                    } else if (!string.IsNullOrWhiteSpace(modId)) {
                        meta.ProvidedIds.Add(modId);
                    }
                } else if (!string.IsNullOrWhiteSpace(modId)) {
                    embedded.Add(modId);
                }
            } else if (isRoot && header.StartsWith("dependencies.", StringComparison.OrdinalIgnoreCase)) {
                string depId = MatchTomlString(block, "modId");
                if (string.IsNullOrWhiteSpace(depId)) continue;
                string type = MatchTomlString(block, "type").ToLowerInvariant();
                string mandatoryStr = MatchTomlBareOrString(block, "mandatory").ToLowerInvariant();
                string range = MatchTomlString(block, "versionRange");
                string side = MatchTomlString(block, "side").ToUpperInvariant();
                if (side == "SERVER") continue;

                if (type == "incompatible" || type == "discouraged") {
                    if (type == "incompatible") meta.ConflictIds.Add(depId);
                } else if (type == "required" || mandatoryStr == "true") {
                    meta.RequiredDeps.Add((depId, range));
                }
            }
        }
    }

    private static string MatchTomlString(string block, string key) {
        var m = Regex.Match(block, $@"^\s*{Regex.Escape(key)}\s*=\s*""([^""]*)""", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value.Trim();
        var m2 = Regex.Match(block, $@"^\s*{Regex.Escape(key)}\s*=\s*'([^']*)'", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return m2.Success ? m2.Groups[1].Value.Trim() : "";
    }

    private static string MatchTomlBareOrString(string block, string key) {
        string s = MatchTomlString(block, key);
        if (!string.IsNullOrEmpty(s)) return s;
        var m = Regex.Match(block, $@"^\s*{Regex.Escape(key)}\s*=\s*([a-zA-Z0-9_.\-]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    private static string NormalizeModId(string id) =>
        (id ?? "").Trim().Replace('-', '_').ToLowerInvariant();
}
