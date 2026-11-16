using System.Text.Json;
using Lp.Extensibility;

namespace Lp.PluginHost.Loading;

/// <summary>插件设置：数据目录下的 settings.json，仅存字符串键值。</summary>
internal sealed class PluginSettingsStore : IPluginSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public PluginSettingsStore(string dataFolder)
    {
        _path = Path.Combine(dataFolder, "settings.json");
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path), JsonOptions);
            if (values is not null)
            {
                foreach (var pair in values)
                {
                    _values[pair.Key] = pair.Value;
                }
            }
        }
        catch (JsonException)
        {
        }
        catch (IOException)
        {
        }
    }

    public string? GetValue(string key)
    {
        lock (_gate)
        {
            return _values.TryGetValue(key, out var value) ? value : null;
        }
    }

    public void SetValue(string key, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate)
        {
            _values[key] = value;
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_values, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
    }
}
