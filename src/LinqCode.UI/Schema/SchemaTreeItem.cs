using System.Collections.ObjectModel;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.Localization;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Schema;

/// <summary>Schema 树节点视图模型。展开时才向 <see cref="SchemaLoader"/> 请求子节点。</summary>
public sealed class SchemaTreeItem : ObservableObject
{
    private readonly SchemaLoader _loader;
    private readonly IConnectionInfo _connection;
    private readonly ILocalizer _localizer;
    private readonly bool _isConnectionRoot;
    private bool _isExpanded;
    private bool _isLoading;
    private bool _loaded;

    public SchemaTreeItem(
        SchemaLoader loader,
        IConnectionInfo connection,
        SchemaNode node,
        ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(localizer);

        _loader = loader;
        _connection = connection;
        Node = node;
        _localizer = localizer;
    }

    private SchemaTreeItem(
        SchemaLoader loader,
        IConnectionInfo connection,
        SchemaNode node,
        ILocalizer localizer,
        bool loaded,
        bool expanded,
        bool loading,
        bool isConnectionRoot = false)
        : this(loader, connection, node, localizer)
    {
        _loaded = loaded;
        _isExpanded = expanded;
        _isLoading = loading;
        _isConnectionRoot = isConnectionRoot;
    }

    /// <summary>连接根节点：展开时从 <see cref="SchemaLoader.LoadRootAsync"/> 加载表/视图。</summary>
    public static SchemaTreeItem CreateConnectionNode(
        SchemaLoader loader,
        IConnectionInfo connection,
        ILocalizer localizer) =>
        new(
            loader,
            connection,
            new SchemaNode(connection.Name, SchemaNodeKind.Connection, ToolTip: connection.Name),
            localizer,
            loaded: false,
            expanded: false,
            loading: false,
            isConnectionRoot: true);

    public SchemaNode Node { get; }

    public IConnectionInfo Connection => _connection;

    public string Name => Node.Name;

    public string? Detail => Node.Detail;

    public string? ToolTip => Node.ToolTip ?? Node.Detail;

    public SchemaNodeKind Kind => Node.Kind;

    public string IconKey => Kind switch
    {
        SchemaNodeKind.Connection => "Database",
        SchemaNodeKind.Folder => "Folder",
        SchemaNodeKind.Table => "Table",
        SchemaNodeKind.View => "View",
        SchemaNodeKind.Column => "Column",
        SchemaNodeKind.StoredProcedure or SchemaNodeKind.Function => "Function",
        _ => "Info",
    };

    public string IconBrushKey => Kind switch
    {
        SchemaNodeKind.Connection => "ConnectionBrush",
        SchemaNodeKind.Folder => "FolderBrush",
        SchemaNodeKind.Table => "TableBrush",
        SchemaNodeKind.View => "ViewBrush",
        SchemaNodeKind.StoredProcedure or SchemaNodeKind.Function => "FunctionBrush",
        _ => "IconMutedBrush",
    };

    public bool IsExpandable => Node.IsExpandable;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value)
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

    public ObservableCollection<SchemaTreeItem> Children { get; } = [];

    public Task EnsureLoadedAsync(CancellationToken cancellationToken = default) => LoadAsync(cancellationToken);

    /// <summary>按名称/类型过滤，返回只含匹配分支的新树；未加载的子树保持可继续展开。</summary>
    public SchemaTreeItem? Filter(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return this;
        }

        var selfMatch = SchemaLoader.Matches(Node, query);
        var children = new List<SchemaTreeItem>();
        if (selfMatch)
        {
            children.AddRange(Children);
        }
        else
        {
            foreach (var child in Children)
            {
                var filtered = child.Filter(query);
                if (filtered is not null)
                {
                    children.Add(filtered);
                }
            }
        }

        if (!selfMatch && children.Count == 0)
        {
            return null;
        }

        var clone = new SchemaTreeItem(
            _loader,
            _connection,
            Node,
            _localizer,
            _loaded,
            selfMatch ? _isExpanded : true,
            _isLoading,
            _isConnectionRoot);
        foreach (var child in children)
        {
            clone.Children.Add(child);
        }

        return clone;
    }

    private async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!IsExpandable || _loaded || _isLoading)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var nodes = _isConnectionRoot
                ? await _loader.LoadRootAsync(_connection, cancellationToken).ConfigureAwait(true)
                : await _loader.LoadChildrenAsync(_connection, Node, cancellationToken).ConfigureAwait(true);
            Children.Clear();
            foreach (var node in nodes)
            {
                Children.Add(new SchemaTreeItem(_loader, _connection, node, _localizer));
            }

            _loaded = true;

            // WPF 默认模板只在有子项时画展开箭头；连接/数据库/分类目录加载前都是空的，
            // 不替用户展开就永远没有入口看到表。
            foreach (var child in Children)
            {
                if (child.Kind is SchemaNodeKind.Connection or SchemaNodeKind.Folder)
                {
                    child.IsExpanded = true;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _loaded = true;
            var error = new SchemaNode(
                _localizer.Format("Schema.Error", ex.Message),
                SchemaNodeKind.Other,
                Detail: ex.GetType().Name,
                ToolTip: ex.ToString());
            Children.Clear();
            Children.Add(new SchemaTreeItem(_loader, _connection, error, _localizer));
        }
        finally
        {
            IsLoading = false;
        }
    }
}
