using System.Collections.Concurrent;
using System.Threading;
using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost.Discovery;

/// <summary>
/// 单进程内的插件发现缓存：组合期建模块表与启动期加载共用同一次清单解析。
/// 以 plugin.json 时间戳/长度、目录时间戳与宿主环境做键；目录内容变化即重新检查。
/// </summary>
public sealed class PluginDiscoveryCache
{
    private const int MaxEntries = 512;

    private readonly ConcurrentDictionary<string, Entry> _entries =
        new(StringComparer.OrdinalIgnoreCase);
    private long _accessSequence;

    internal int Count => _entries.Count;

    /// <summary>返回缓存项；清单/目录/宿主环境任一变化都会重新执行完整校验。</summary>
    public PluginDiscoveryItem Inspect(string directory, PluginHostEnvironment environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(environment);

        var fullPath = Path.GetFullPath(directory);
        var stamp = CreateStamp(fullPath, environment);
        if (stamp is not null &&
            _entries.TryGetValue(fullPath, out var cached) &&
            string.Equals(cached.Stamp, stamp, StringComparison.Ordinal))
        {
            // 命中也刷新 LRU 序号，使淘汰反映真实使用频率而非写入顺序。
            _entries[fullPath] = cached with { LastAccess = Interlocked.Increment(ref _accessSequence) };
            return cached.Item;
        }

        var item = PluginDiscovery.InspectCore(fullPath, environment);
        if (stamp is not null)
        {
            if (_entries.Count >= MaxEntries)
            {
                EvictOne();
            }

            _entries[fullPath] = new Entry(stamp, item, Interlocked.Increment(ref _accessSequence));
        }

        return item;
    }

    private void EvictOne()
    {
        // 只淘汰最久未访问的一条，避免 Clear() 造成的缓存雪崩（全量重走磁盘校验）。
        string? oldestKey = null;
        long oldestAccess = long.MaxValue;
        foreach (var pair in _entries)
        {
            if (pair.Value.LastAccess < oldestAccess)
            {
                oldestAccess = pair.Value.LastAccess;
                oldestKey = pair.Key;
            }
        }

        if (oldestKey is not null)
        {
            _entries.TryRemove(oldestKey, out _);
        }
    }

    public void Invalidate(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _entries.TryRemove(Path.GetFullPath(directory), out _);
    }

    private static string? CreateStamp(string directory, PluginHostEnvironment environment)
    {
        try
        {
            var manifest = new FileInfo(Path.Combine(directory, "plugin.json"));
            if (!manifest.Exists)
            {
                return null;
            }

            var directoryInfo = new DirectoryInfo(directory);
            return string.Join(
                '\0',
                manifest.LastWriteTimeUtc.Ticks,
                manifest.Length,
                directoryInfo.LastWriteTimeUtc.Ticks,
                environment.HostVersion,
                environment.HostApiVersion,
                environment.RuntimeMoniker,
                environment.RequireSignature,
                environment.SignaturePublicKey ?? string.Empty);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record Entry(string Stamp, PluginDiscoveryItem Item, long LastAccess);
}
