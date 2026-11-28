using System.Collections.Concurrent;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Schema;

/// <summary>Schema 懒加载与缓存。仅在展开节点时访问数据库，同一节点不重复查询。</summary>
/// <remarks>
/// 并发模型：LoadAsync 在 <c>ConfigureAwait(false)</c> 之后写缓存（线程池线程），
/// Invalidate 由 UI 线程在删除连接时调用——读写来自不同线程，缓存必须是并发容器。
/// </remarks>
public sealed class SchemaLoader
{
    private readonly Func<string, ISchemaProvider?> _providerLookup;
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<SchemaNode>> _roots = [];
    private readonly ConcurrentDictionary<string, IReadOnlyList<SchemaNode>> _children =
        new(StringComparer.Ordinal);

    public SchemaLoader(Func<string, ISchemaProvider?> providerLookup)
    {
        ArgumentNullException.ThrowIfNull(providerLookup);
        _providerLookup = providerLookup;
    }

    public bool HasProvider(string driverId) => _providerLookup(driverId) is not null;

    public async Task<IReadOnlyList<SchemaNode>> LoadRootAsync(
        IConnectionInfo connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (_roots.TryGetValue(connection.Id, out var cached))
        {
            return cached;
        }

        var provider = RequireProvider(connection);
        var nodes = await provider.GetRootAsync(connection, cancellationToken).ConfigureAwait(false);
        _roots[connection.Id] = nodes;
        return nodes;
    }

    public async Task<IReadOnlyList<SchemaNode>> LoadChildrenAsync(
        IConnectionInfo connection,
        SchemaNode node,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(node);

        var key = CacheKey(connection, node);
        if (_children.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var provider = RequireProvider(connection);
        var nodes = await provider.GetChildrenAsync(connection, node, cancellationToken).ConfigureAwait(false);
        _children[key] = nodes;
        return nodes;
    }

    /// <summary>清除缓存；传入连接时只清除该连接。</summary>
    public void Invalidate(Guid? connectionId = null)
    {
        if (connectionId is null)
        {
            _roots.Clear();
            _children.Clear();
            return;
        }

        _roots.TryRemove(connectionId.Value, out _);
        var prefix = connectionId.Value.ToString("N") + "/";
        foreach (var key in _children.Keys.ToArray())
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                _children.TryRemove(key, out _);
            }
        }
    }

    public static bool Matches(SchemaNode node, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return node.Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)
            || (node.Detail?.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public static IReadOnlyList<SchemaNode> Filter(IEnumerable<SchemaNode> nodes, string? query)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        if (string.IsNullOrWhiteSpace(query))
        {
            return nodes.ToArray();
        }

        return nodes.Where(node => Matches(node, query)).ToArray();
    }

    private ISchemaProvider RequireProvider(IConnectionInfo connection)
    {
        var provider = _providerLookup(connection.DriverId)
            ?? throw new InvalidOperationException(
                LocalizationHub.Current?.Format("Error.SchemaUnavailable", connection.DriverId)
                ?? $"No schema provider is available for driver {connection.DriverId}.");
        return provider;
    }

    private static string CacheKey(IConnectionInfo connection, SchemaNode node) =>
        $"{connection.Id:N}/{node.Kind}/{node.Path}/{node.Name}";
}
