using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Schema;

public partial class SchemaTreeView : UserControl
{
    public static readonly DependencyProperty ConnectionsProperty = DependencyProperty.Register(
        nameof(Connections),
        typeof(IEnumerable),
        typeof(SchemaTreeView),
        new PropertyMetadata(null, OnConnectionsChanged));

    public static readonly DependencyProperty SelectedConnectionProperty = DependencyProperty.Register(
        nameof(SelectedConnection),
        typeof(IConnectionInfo),
        typeof(SchemaTreeView),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedConnectionChanged));

    public static readonly DependencyProperty LoaderProperty = DependencyProperty.Register(
        nameof(Loader),
        typeof(SchemaLoader),
        typeof(SchemaTreeView),
        new PropertyMetadata(null, OnLoaderChanged));

    private readonly ObservableCollection<SchemaTreeItem> _roots = [];
    private readonly List<SchemaTreeItem> _loadedRoots = [];
    private readonly DispatcherTimer _searchTimer;
    private int _loadVersion;
    private bool _loaded;

    public SchemaTreeView()
    {
        InitializeComponent();
        SchemaTree.ItemsSource = _roots;

        // 过滤要克隆整棵匹配子树；逐键触发会在长 schema 上放大成可感知的卡顿。
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            ApplyFilter();
        };

        Loaded += (_, _) => _ = ReloadAsync();
    }

    /// <summary>双击表/视图/列时触发，参数为对应的 <see cref="SchemaNode"/>。</summary>
    public event EventHandler<SchemaNode>? NodeActivated;

    /// <summary>右键/管理菜单里的表维护请求（编辑数据、建表、改名、删表）。</summary>
    public event EventHandler<SchemaCommandRequestedEventArgs>? CommandRequested;

    public IEnumerable? Connections
    {
        get => (IEnumerable?)GetValue(ConnectionsProperty);
        set => SetValue(ConnectionsProperty, value);
    }

    public IConnectionInfo? SelectedConnection
    {
        get => (IConnectionInfo?)GetValue(SelectedConnectionProperty);
        set => SetValue(SelectedConnectionProperty, value);
    }

    public SchemaLoader? Loader
    {
        get => (SchemaLoader?)GetValue(LoaderProperty);
        set => SetValue(LoaderProperty, value);
    }

    public void Refresh()
    {
        Loader?.Invalidate();
        _loadedRoots.Clear();
        _ = ReloadAsync();
    }

    private static void OnConnectionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (SchemaTreeView)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= view.OnConnectionsCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += view.OnConnectionsCollectionChanged;
        }

        view.UpdateEmptyState();
        _ = view.ReloadAsync();
    }

    private static void OnSelectedConnectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SchemaTreeView)d).OnSelectedConnectionChanged();

    private static void OnLoaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        _ = ((SchemaTreeView)d).ReloadAsync();

    private void OnConnectionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        _ = ReloadAsync();

    private void OnSelectedConnectionChanged()
    {
        var connection = SelectedConnection;
        if (connection is null)
        {
            return;
        }

        var match = _loadedRoots.FirstOrDefault(root => root.Connection.Id == connection.Id);
        if (match is not null && !match.IsExpanded)
        {
            match.IsExpanded = true;
        }
    }

    private async Task ReloadAsync()
    {
        var version = ++_loadVersion;
        _roots.Clear();
        _loadedRoots.Clear();
        _loaded = false;
        UpdateEmptyState();

        var loader = Loader;
        var connections = Connections?.Cast<IConnectionInfo>().ToList() ?? [];
        if (loader is null || connections.Count == 0)
        {
            return;
        }

        try
        {
            var localizer = LocalizationHub.Current!;
            foreach (var connection in connections)
            {
                _loadedRoots.Add(SchemaTreeItem.CreateConnectionNode(loader, connection, localizer));
            }

            if (version != _loadVersion)
            {
                return;
            }

            _loaded = true;
            var selected = SelectedConnection ?? connections[0];
            var root = _loadedRoots.FirstOrDefault(item => item.Connection.Id == selected.Id)
                ?? _loadedRoots[0];
            root.IsExpanded = true;
            ApplyFilter();
        }
        catch (Exception ex)
        {
            if (version != _loadVersion)
            {
                return;
            }

            EmptyText.Text = LocalizationHub.Current?.Format("Schema.Error", ex.Message) ?? ex.Message;
            EmptyHint.Visibility = Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Visible;
        }
    }

    private void ApplyFilter()
    {
        var query = SearchBox.Text;
        _roots.Clear();
        foreach (var root in _loadedRoots)
        {
            var filtered = root.Filter(query);
            if (filtered is not null)
            {
                _roots.Add(filtered);
            }
        }

        UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        if (_roots.Count > 0)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            return;
        }

        var hasConnections = Connections is not null && Connections.Cast<object>().Any();
        EmptyHint.Visibility = hasConnections ? Visibility.Collapsed : Visibility.Visible;
        if (!hasConnections)
        {
            EmptyText.Text = LocalizationHub.Current?["Schema.NoConnection"] ?? "No connection";
        }
        else if (!string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            EmptyText.Text = LocalizationHub.Current?["Schema.NoMatches"] ?? "No matches";
        }
        else if (_loaded)
        {
            EmptyText.Text = LocalizationHub.Current?["Explorer.EmptyFolder"] ?? "(empty)";
        }
        else
        {
            EmptyText.Text = LocalizationHub.Current?["Schema.Loading"] ?? "Loading...";
        }

        EmptyState.Visibility = Visibility.Visible;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        _searchTimer.Stop();
        ApplyFilter();
        SearchBox.Focus();
    }

    private void OnSearchToggleChanged(object sender, RoutedEventArgs e)
    {
        var show = SearchToggle.IsChecked == true;
        SearchPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            SearchBox.Focus();
        }
        else if (!string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = string.Empty;
            _searchTimer.Stop();
            ApplyFilter();
        }
    }

    private void OnManageClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button)
        {
            return;
        }

        ManageNewTableMenuItem.IsEnabled = SelectedConnection is not null;
        // 表管理需要一张选中的表；树里没选中表时置灰，避免打开窗口后没有可管理的目标。
        ManageTableManagerMenuItem.IsEnabled = (SchemaTree.SelectedItem as SchemaTreeItem)?.Kind
            is SchemaNodeKind.Table or SchemaNodeKind.View;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnTreeContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(SchemaTree, source) is not TreeViewItem container ||
            container.DataContext is not SchemaTreeItem item)
        {
            e.Handled = true;
            return;
        }

        container.IsSelected = true;
        var isTable = item.Kind == SchemaNodeKind.Table;
        var isData = item.Kind is SchemaNodeKind.Table or SchemaNodeKind.View;
        EditDataMenuItem.Visibility = isData ? Visibility.Visible : Visibility.Collapsed;
        RenameTableMenuItem.Visibility = isTable ? Visibility.Visible : Visibility.Collapsed;
        DropTableMenuItem.Visibility = isTable ? Visibility.Visible : Visibility.Collapsed;
        NewTableMenuItem.Visibility = SelectedConnection is not null ? Visibility.Visible : Visibility.Collapsed;
        // 数据库管理看整库（任何节点上都可用），表管理直达右键的那张表。
        var hasConnection = SelectedConnection is not null;
        ManagerSeparator.Visibility = hasConnection ? Visibility.Visible : Visibility.Collapsed;
        TableManagerMenuItem.Visibility = isData && hasConnection ? Visibility.Visible : Visibility.Collapsed;
        TableSeparator.Visibility = isTable ? Visibility.Visible : Visibility.Collapsed;

        // 重命名 / 复位名称 / 复制数据库名只对连接根本身有意义：表节点上改名会让人以为在改表。
        var isConnection = item.Kind == SchemaNodeKind.Connection;
        ConnectionSeparator.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
        RenameConnectionMenuItem.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
        ResetConnectionNameMenuItem.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
        CopyDatabaseNameMenuItem.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEditDataClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.EditData);

    private void OnNewTableClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.NewTable);

    private void OnDatabaseManagerClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.OpenDatabaseManager);

    private void OnTableManagerClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.OpenTableManager);

    private void OnRenameTableClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.RenameTable);

    private void OnDropTableClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.DropTable);

    private void RaiseCommand(SchemaCommandKind command)
    {
        var node = (SchemaTree.SelectedItem as SchemaTreeItem)?.Node;
        CommandRequested?.Invoke(this, new SchemaCommandRequestedEventArgs(command, node));
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is SchemaTreeItem item && SelectedConnection?.Id != item.Connection.Id)
        {
            SelectedConnection = item.Connection;
        }
    }

    private void OnTreeDoubleClick(object sender, MouseButtonEventArgs e) => ActivateSelected();

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ActivateSelected();
        }
    }

    private void ActivateSelected()
    {
        if (SchemaTree.SelectedItem is not SchemaTreeItem item)
        {
            return;
        }

        if (item.Kind is SchemaNodeKind.Connection or SchemaNodeKind.Folder)
        {
            item.IsExpanded = !item.IsExpanded;
            return;
        }

        if (item.Kind is SchemaNodeKind.Table or SchemaNodeKind.View or SchemaNodeKind.Column
            or SchemaNodeKind.StoredProcedure or SchemaNodeKind.Function)
        {
            NodeActivated?.Invoke(this, item.Node);
        }
    }
}
