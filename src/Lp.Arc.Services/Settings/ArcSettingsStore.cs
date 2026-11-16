using System.Text.Json;

namespace Lp.Arc.Services.Settings;

/// <summary>
/// Arc 自己的设置文件：落在漫游目录的 <c>arc/settings.json</c>，与 WPF 版的 <c>settings.json</c> 分开。
/// </summary>
/// <remarks>
/// 读失败一律回默认值：一份写坏的配置不该让前端起不来，用户至少还能进界面把设置改回来。
/// 写采用「同目录临时文件 + 覆盖移动」，避免进程在写一半时退出留下半截 JSON。
/// </remarks>
public sealed class ArcSettingsStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public string FilePath { get; } = filePath;

    public ArcPreferences Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new ArcPreferences();
            }

            var json = File.ReadAllText(FilePath);
            return (JsonSerializer.Deserialize<ArcPreferences>(json, Options) ?? new ArcPreferences()).Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new ArcPreferences();
        }
    }

    public void Save(ArcPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = Path.Combine(directory ?? string.Empty, $".settings-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(preferences.Normalize(), Options));
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
