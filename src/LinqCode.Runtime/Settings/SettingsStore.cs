using System.Text.Json;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.Settings;

/// <summary>settings.json 的读取与原子保存；损坏时备份并以默认值启动。</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private readonly string _path;
    private volatile IReadOnlyList<string> _warnings = [];

    public SettingsStore(string path) => _path = path;

    public IReadOnlyList<string> LastWarnings => _warnings;

    public AppSettings Load()
    {
        var warnings = new List<string>();
        _warnings = warnings;

        if (!File.Exists(_path))
        {
            return new AppSettings();
        }

        try
        {
            var json = AtomicFile.ReadAllText(_path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

            if (settings.Version > SettingsSchema.CurrentVersion)
            {
                warnings.Add($"设置版本 {settings.Version} 高于应用支持的 {SettingsSchema.CurrentVersion}，已备份并使用默认值。");
                AtomicFile.Backup(_path, "version");
                return new AppSettings();
            }

            if (settings.Version < SettingsSchema.CurrentVersion)
            {
                settings = SettingsMigrator.Migrate(settings, settings.Version);
            }

            return SettingsSecretValidator.Sanitize(settings, warnings);
        }
        catch (JsonException)
        {
            AtomicFile.Backup(_path, "corrupt");
            return new AppSettings();
        }
        catch (NotSupportedException)
        {
            AtomicFile.Backup(_path, "migrate");
            return new AppSettings();
        }
        catch (IOException ex)
        {
            warnings.Add($"读取设置失败：{ex.Message}");
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var warnings = new List<string>();
        _warnings = warnings;

        var sanitized = SettingsSecretValidator.Sanitize(settings, warnings);
        var json = JsonSerializer.Serialize(sanitized, JsonOptions);
        AtomicFile.WriteAllText(_path, json);
    }

    /// <summary>从指定版本生成迁移后的默认设置，供启动流程与测试使用。</summary>
    public static AppSettings Migrate(int fromVersion) =>
        SettingsMigrator.Migrate(new AppSettings { Version = Math.Max(0, fromVersion) }, Math.Max(0, fromVersion));
}
