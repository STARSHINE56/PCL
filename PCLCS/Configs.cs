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

    // 增强功能：AI 崩溃分析、跨实例同步、CurseForge 密钥与内存优化

    public static readonly ConfigEntry<string> AiApiBaseUrl = new("EnhancedAiApiBaseUrl", "https://api.openai.com/v1");
    public static readonly ConfigEntry<string> AiApiKey = new("EnhancedAiApiKey", "");
    public static readonly ConfigEntry<string> AiModel = new("EnhancedAiModel", "gpt-4o-mini");
    public static readonly ConfigEntry<bool> SyncServersEnabled = new("EnhancedSyncServersEnabled", false);
    public static readonly ConfigEntry<bool> SyncOptionsEnabled = new("EnhancedSyncOptionsEnabled", false);
    public static readonly ConfigEntry<string> SyncOptionsKeys = new("EnhancedSyncOptionsKeys", InstanceSyncService.DefaultOptionKeys);
    public static readonly ConfigEntry<string> CurseForgeApiKey = new("EnhancedCurseForgeApiKey", "");
    public static readonly ConfigEntry<int> InitialRamMode = new("EnhancedInitialRamMode", 0); // 0=默认, 1=25%, 2=50%, 3=75%, 4=100%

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
