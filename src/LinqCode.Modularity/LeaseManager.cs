using LinqCode.Abstractions.Modules;

namespace LinqCode.Modularity;

/// <summary>按模块统计持有者租约；依赖租约和外部使用都走同一账本。</summary>
public sealed class LeaseManager
{
    private readonly Dictionary<string, Dictionary<string, int>> _leases =
        new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>租约数量变化后通知模块 id；由卸载策略决定取消或启动空闲计时。</summary>
    public event Action<string>? Changed;

    public int Count(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            return _leases.TryGetValue(moduleId, out var owners)
                ? owners.Values.Sum()
                : 0;
        }
    }

    public IReadOnlyList<string> GetOwners(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            return _leases.TryGetValue(moduleId, out var owners)
                ? owners.Keys.OrderBy(owner => owner, StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();
        }
    }

    public void Acquire(string moduleId, string ownerId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        ArgumentException.ThrowIfNullOrEmpty(ownerId);
        lock (_gate)
        {
            if (!_leases.TryGetValue(moduleId, out var owners))
            {
                owners = new Dictionary<string, int>(StringComparer.Ordinal);
                _leases[moduleId] = owners;
            }

            owners[ownerId] = owners.GetValueOrDefault(ownerId) + 1;
        }

        Changed?.Invoke(moduleId);
    }

    public void Release(string moduleId, string ownerId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        ArgumentException.ThrowIfNullOrEmpty(ownerId);
        lock (_gate)
        {
            if (!_leases.TryGetValue(moduleId, out var owners) ||
                !owners.TryGetValue(ownerId, out var count))
            {
                throw new ModuleException(
                    ModuleErrorCodes.Leased,
                    $"模块 {moduleId} 没有来自 {ownerId} 的租约");
            }

            if (count <= 1)
            {
                owners.Remove(ownerId);
                if (owners.Count == 0)
                {
                    _leases.Remove(moduleId);
                }
            }
            else
            {
                owners[ownerId] = count - 1;
            }
        }

        Changed?.Invoke(moduleId);
    }
}

internal sealed class ModuleLease : IModuleLease
{
    private readonly LeaseManager _leases;
    private int _disposed;

    public ModuleLease(LeaseManager leases, string moduleId, string ownerId)
    {
        _leases = leases;
        ModuleId = moduleId;
        OwnerId = ownerId;
    }

    public string ModuleId { get; }

    public string OwnerId { get; }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _leases.Release(ModuleId, OwnerId);
        }

        return ValueTask.CompletedTask;
    }
}
