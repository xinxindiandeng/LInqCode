using System.Collections.Concurrent;
using System.Collections.Specialized;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Schema;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Drivers.EFCore;

namespace LinqCode.Arc.Services.Connections;

/// <summary>
/// Schema 树节点：懒加载子项，展开失败时把原因作为子节点显示，而不是让整棵树崩掉。
/// </summary>
public sealed class ArcSchemaNode : ObservableObject
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<ArcSchemaNode>>>? _loader;
    private bool _isExpanded;
    private bool _isLoaded;
    private bool _isLoading;

    internal ArcSchemaNode(
        string name,
        SchemaNodeKind kind,
        string? detail,
        string? toolTip,
        Func<CancellationToken, Task<IReadOnlyList<ArcSchemaNode>>>? loader,
        ArcConnection connection)
    {
        Name = name;
        Kind = kind;
        Detail = detail;
        ToolTip = toolTip;
        _loader = loader;
        Connection = connection;
    }

    public string Name { get; }

    public SchemaNodeKind Kind { get; }

    public string? Detail { get; }

    public string? ToolTip { get; }

    /// <summary>节点所属连接；表和视图的右键操作靠它解析真实连接串。</summary>
    public ArcConnection Connection { get; }

    public BulkObservableCollection<ArcSchemaNode> Children { get; } = new();

    public bool IsExpandable => _loader is not null;

    /// <summary>展开状态：第一次展开时触发加载（TreeView 绑定它）。</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!SetProperty(ref _isExpanded, value))
            {
                return;
            }

            if (value)
            {
                _ = LoadAsync();
            }
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>节点图标：连接 / 表 / 视图 / 列各有形状，界面不必认识枚举。</summary>
    public string Glyph => Kind switch
    {
        SchemaNodeKind.Connection => "▣",
        SchemaNodeKind.Table => "▦",
        SchemaNodeKind.View => "◫",
        SchemaNodeKind.Column => "│",
        SchemaNodeKind.StoredProcedure => "ƒ",
        SchemaNodeKind.Function => "ƒ",
        SchemaNodeKind.Folder => "▸",
        _ => "•",
    };

    internal static ArcSchemaNode Error(string message, ArcConnection connection) =>
        new(message, SchemaNodeKind.Other, ArcLocalizationHub.Current?["Schema.ExpandFailed"] ?? "展开失败", message, loader: null, connection);

    internal async Task LoadAsync()
    {
        if (_loader is null || _isLoaded || _isLoading)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var nodes = await _loader(CancellationToken.None).ConfigureAwait(true);
            Children.ReplaceAll(nodes);

            _isLoaded = true;
        }
#pragma warning disable CA1031 // Schema 是辅助视图：任何驱动异常都应显示在树上，而不是打断整个前端。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Children.Add(Error(ex.Message, Connection));
        }
        finally
        {
            IsLoading = false;
        }
    }
}

/// <summary>
/// Schema 树门面：把连接列表变成一组可展开的根节点，并把子节点加载委托给驱动的
/// <see cref="ISchemaProvider"/>。缓存与 WPF 版的 <c>SchemaLoader</c> 同语义。
/// </summary>
/// <remarks>
/// 缓存必须是并发容器：LoadAsync 在 <c>ConfigureAwait(false)</c> 之后写缓存（线程池线程），
/// 树展开与 AI 的 <c>LoadRootNodesAsync</c> 可并发调用，Invalidate 由 UI 线程触发。
/// </remarks>
public sealed class ArcSchemaService : ObservableObject
{
    private readonly ArcConnectionService _connections;
    private readonly Dictionary<string, ISchemaProvider> _providers;
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<SchemaNode>> _roots = [];
    private readonly ConcurrentDictionary<string, IReadOnlyList<SchemaNode>> _children =
        new(StringComparer.Ordinal);

    public ArcSchemaService(ArcConnectionService connections)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _providers = EfCoreDrivers.CreateSchemaProviders()
            .GroupBy(provider => provider.DriverId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        _connections.Connections.CollectionChanged += OnConnectionsChanged;
        Rebuild();
    }

    /// <summary>连接区的根节点：每个连接一项，展开时加载表/视图。</summary>
    public BulkObservableCollection<ArcSchemaNode> Roots { get; } = new();

    public bool IsEmpty => Roots.Count == 0;

    public bool HasRoots => Roots.Count > 0;

    private static InvalidOperationException MissingProvider(string driverId) => new(
        ArcLocalizationHub.Current?.Format("Error.SchemaUnavailable", driverId)
            ?? $"驱动 {driverId} 没有可用的 Schema 提供方。");

    /// <summary>供 AI 的 Schema 访问端口使用：当前连接的第一层节点名。</summary>
    public async Task<IReadOnlyList<SchemaNode>> LoadRootNodesAsync(
        ArcConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (_roots.TryGetValue(connection.Id, out var cached))
        {
            return cached;
        }

        if (!_providers.TryGetValue(connection.DriverId, out var provider))
        {
            throw MissingProvider(connection.DriverId);
        }

        var info = await _connections.ResolveInfoAsync(connection, cancellationToken).ConfigureAwait(false);
        var nodes = await provider.GetRootAsync(info, cancellationToken).ConfigureAwait(false);
        _roots[connection.Id] = nodes;
        return nodes;
    }

    public async Task<IReadOnlyList<SchemaNode>> LoadChildrenAsync(
        ArcConnection connection,
        SchemaNode node,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(node);

        var key = $"{connection.Id:N}/{node.Kind}/{node.Path}/{node.Name}";
        if (_children.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (!_providers.TryGetValue(connection.DriverId, out var provider))
        {
            throw MissingProvider(connection.DriverId);
        }

        var info = await _connections.ResolveInfoAsync(connection, cancellationToken).ConfigureAwait(false);
        var nodes = await provider.GetChildrenAsync(info, node, cancellationToken).ConfigureAwait(false);
        _children[key] = nodes;
        return nodes;
    }

    /// <summary>连接列表变化后重建根节点（编辑连接会换掉显示名与描述）。</summary>
    public void Rebuild()
    {
        var nodes = new List<ArcSchemaNode>(_connections.Connections.Count);
        foreach (var connection in _connections.Connections)
        {
            nodes.Add(new ArcSchemaNode(
                connection.Name,
                SchemaNodeKind.Connection,
                connection.Description,
                connection.Description,
                token => LoadRootUiAsync(connection, token),
                connection)
            {
                IsExpanded = false,
            });
        }

        Roots.ReplaceAll(nodes);
        RaiseEmptyChanged();
    }

    /// <summary>清缓存；传入连接时只清该连接。</summary>
    public void Invalidate(Guid? connectionId = null)
    {
        if (connectionId is null)
        {
            _roots.Clear();
            _children.Clear();
            Rebuild();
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

        Rebuild();
    }

    private async Task<IReadOnlyList<ArcSchemaNode>> LoadRootUiAsync(
        ArcConnection connection,
        CancellationToken cancellationToken)
    {
        var nodes = await LoadRootNodesAsync(connection, cancellationToken).ConfigureAwait(true);
        return nodes.Select(node => ToUiNode(connection, node)).ToArray();
    }

    private ArcSchemaNode ToUiNode(ArcConnection connection, SchemaNode node) =>
        new(
            node.Name,
            node.Kind,
            node.Detail,
            node.ToolTip ?? node.Detail,
            node.IsExpandable
                ? token => LoadChildrenUiAsync(connection, node, token)
                : null,
            connection);

    private async Task<IReadOnlyList<ArcSchemaNode>> LoadChildrenUiAsync(
        ArcConnection connection,
        SchemaNode node,
        CancellationToken cancellationToken)
    {
        var nodes = await LoadChildrenAsync(connection, node, cancellationToken).ConfigureAwait(true);
        return nodes.Select(child => ToUiNode(connection, child)).ToArray();
    }

    private void OnConnectionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void RaiseEmptyChanged()
    {
        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(HasRoots));
    }
}
