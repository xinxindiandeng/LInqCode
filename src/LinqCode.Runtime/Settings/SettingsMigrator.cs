namespace LinqCode.Runtime.Settings;

/// <summary>逐级迁移。失败时由 SettingsStore 备份原件并回退默认值。</summary>
public static class SettingsMigrator
{
    public static AppSettings Migrate(AppSettings settings, int fromVersion)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (fromVersion > SettingsSchema.CurrentVersion)
        {
            throw new NotSupportedException($"设置版本 {fromVersion} 高于当前支持的 {SettingsSchema.CurrentVersion}。");
        }

        var version = fromVersion;
        var current = settings;
        while (version < SettingsSchema.CurrentVersion)
        {
            current = version switch
            {
                0 => MigrateV0ToV1(current),
                _ => current,
            };

            version++;
        }

        return current;
    }

    private static AppSettings MigrateV0ToV1(AppSettings settings) =>
        new()
        {
            Version = 1,
            Ui = settings.Ui,
            Editor = settings.Editor,
            Execution = settings.Execution,
            Results = settings.Results,
            Files = settings.Files,
            Ai = settings.Ai,
            Updates = settings.Updates,
            Plugins = settings.Plugins,
            Extra = settings.Extra,
        };
}
