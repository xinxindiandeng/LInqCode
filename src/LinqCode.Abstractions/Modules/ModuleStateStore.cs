using System.Text.Json;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Abstractions.Modules;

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
            var file = JsonSerializer.Deserialize<StateFile>(AtomicFile.ReadAllText(_path), JsonOptions);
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
        var file = new StateFile
        {
            Disabled = _disabled.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
        };
        // 目录自建、唯一临时名、覆盖移动与重试都在 AtomicFile 里。
        // 原先用固定 ".tmp" 名：同进程并发 Save 会互相覆盖，且替换被拒时没有重试。
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(file, JsonOptions));
    }

    private sealed class StateFile
    {
        public int Version { get; set; } = 2;

        public string[]? Disabled { get; set; }
    }
}
