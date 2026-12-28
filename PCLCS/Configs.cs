namespace PCLCS;
public static class Configs {

    public static readonly DynamicConfigEntry<McInstallManifest> McInstallManifest = new("MinecraftInstallManifest", null);

    // Java

    /// <summary> 当前 Java 相关配置的版本。0 代表尚未从老的 Settings 系统中迁移。</summary>
    public static readonly ConfigEntry<int> JavaConfigVersion = new("JavaConfigVersion", 0);
    public static readonly ConfigEntry<ConcurrentList<Java>> JavaList = new("JavaList", []);
    public static readonly ConfigEntry<List<string>> JavaRemovedList = new("JavaRemovedList", []);
    public static readonly DynamicConfigEntry<bool> JavaMigrated = new("InstanceMigratedJava", false);
    public static readonly DynamicConfigEntry<Java> JavaForced = new("InstanceForcedJava", null);

    // 提示

    public static readonly ConfigEntry<bool> HintModifyInstanceWarning = new("HintModifyInstanceWarning", false);

    // STARSHINE Launcher (SHL) 智能自动化配置（默认开启、输入即自动保存）

    public static readonly ConfigEntry<string> AiApiBaseUrl = new("EnhancedAiApiBaseUrl", "https://api.openai.com/v1");
    public static readonly ConfigEntry<string> AiApiKey = new("EnhancedAiApiKey", "");
    public static readonly ConfigEntry<string> AiModel = new("EnhancedAiModel", "gpt-4o-mini");
    public static readonly ConfigEntry<bool> SyncServersEnabled = new("EnhancedSyncServersEnabled", true);
    public static readonly ConfigEntry<bool> SyncOptionsEnabled = new("EnhancedSyncOptionsEnabled", true);
    public static readonly ConfigEntry<string> SyncOptionsKeys = new("EnhancedSyncOptionsKeys", InstanceSyncService.DefaultOptionKeys);
    public static readonly ConfigEntry<string> CurseForgeApiKey = new("EnhancedCurseForgeApiKey", "");
    public static readonly ConfigEntry<int> InitialRamMode = new("EnhancedInitialRamMode", 0);
    public static readonly ConfigEntry<bool> AutoMirrorOptimize = new("EnhancedAutoMirrorOptimize", true);
    public static readonly ConfigEntry<bool> AutoPreLaunchGuard = new("EnhancedAutoPreLaunchGuard", true);
    public static readonly ConfigEntry<bool> AutoCleanGarbage = new("EnhancedAutoCleanGarbage", true);

    static Configs() {
        /// 当 JavaForced 获取到一个不在 JavaList 中的值时，将其重置为 null。
        JavaForced.PreviewGet += (args, provider) => {
            if (args.Value is not null && !JavaList.Get()!.Contains(args.Value)) {
                args.Value = null;
                JavaForced.Reset(provider);
            }
        };
    }
}
