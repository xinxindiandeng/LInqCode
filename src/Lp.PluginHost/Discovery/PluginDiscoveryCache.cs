using System.Collections.Concurrent;
using Lp.Abstractions.Plugins;

namespace Lp.PluginHost.Discovery;

/// <summary>
/// 单进程内的插件发现缓存：组合期建模块表与启动期加载共用同一次清单解析。
/// 以 plugin.json 时间戳/长度、目录时间戳与宿主环境做键；目录内容变化即重新检查。
/// </summary>
public sealed class PluginDiscoveryCache
{
    private const int MaxEntries = 512;

    private readonly ConcurrentDictionary<string, Entry> _entries =
        new(StringComparer.OrdinalIgnoreCase);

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
            return cached.Item;
        }

        var item = PluginDiscovery.InspectCore(fullPath, environment);
        if (stamp is not null)
        {
            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }

            _entries[fullPath] = new Entry(stamp, item);
        }

        return item;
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

    private sealed record Entry(string Stamp, PluginDiscoveryItem Item);
}
