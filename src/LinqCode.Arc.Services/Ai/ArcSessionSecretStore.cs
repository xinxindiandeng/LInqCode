using LinqCode.Abstractions.Connections;

namespace LinqCode.Arc.Services.Ai;

/// <summary>会话级密钥：只存在内存里，退出即失效；磁盘上永远只有 settings.json 里的引用。</summary>
public sealed class ArcSessionSecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public bool IsAvailable => true;

    public Task SetAsync(string key, string secret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(secret);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _values[key] = secret;
        }

        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);
        }
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _values.Remove(key);
        }

        return Task.CompletedTask;
    }
}
