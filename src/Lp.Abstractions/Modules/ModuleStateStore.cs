using System.Text.Json;

namespace Lp.Abstractions.Modules;

/// <summary>模块用户状态持久化；当前只记录禁用集合，读取兼容旧版 plugin-state 结构。</summary>
public sealed class ModuleStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly HashSet<string> _disabled = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ModuleStateStore(string stateRoot, string fileName = "modules-state.json")
    {
        ArgumentException.ThrowIfNullOrEmpty(stateRoot);
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        _path = Path.Combine(stateRoot, fileName);
        Load();
    }

    public bool IsDisabled(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            return _disabled.Contains(moduleId);
        }
    }

    public void SetDisabled(string moduleId, bool disabled)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            if (disabled ? _disabled.Add(moduleId) : _disabled.Remove(moduleId))
            {
                Save();
            }
        }
    }

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            var file = JsonSerializer.Deserialize<StateFile>(File.ReadAllText(_path), JsonOptions);
            if (file?.Disabled is null)
            {
                return;
            }

            foreach (var id in file.Disabled)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    _disabled.Add(id);
                }
            }
        }
        catch (JsonException)
        {
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        var file = new StateFile
        {
            Disabled = _disabled.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
        };
        File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }

    private sealed class StateFile
    {
        public int Version { get; set; } = 2;

        public string[]? Disabled { get; set; }
    }
}
