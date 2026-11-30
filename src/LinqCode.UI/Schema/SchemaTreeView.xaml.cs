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

    private void RaiseCommand(SchemaCommandKind command)
    {
        var node = (SchemaTree.SelectedItem as SchemaTreeItem)?.Node;
        CommandRequested?.Invoke(this, new SchemaCommandRequestedEventArgs(command, node));
    }
}
