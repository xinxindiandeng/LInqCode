using System.Text.Json;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Arc.Services.Settings;

/// <summary>
/// Arc 自己的设置文件：落在漫游目录的 <c>arc/settings.json</c>，与 WPF 版的 <c>settings.json</c> 分开。
/// </summary>
/// <remarks>
/// 读失败一律回默认值：一份写坏的配置不该让前端起不来，用户至少还能进界面把设置改回来。
/// 读写都走 <see cref="AtomicFile"/>：这里原本自建了一份「同目录临时文件 + 覆盖移动」，
/// 没有重试，读者恰好持有句柄时 Save 会直接抛 <see cref="IOException"/>（架构审计 §5.2）。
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

            var json = AtomicFile.ReadAllText(FilePath);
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

        // 目录自建、GUID 临时名、覆盖移动与重试都在 AtomicFile 里，这里不再自建一份。
        AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(preferences.Normalize(), Options));
    }
}
