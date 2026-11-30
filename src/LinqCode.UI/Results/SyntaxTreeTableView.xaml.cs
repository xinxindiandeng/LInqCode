using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

/// <summary>
/// Syntax 页签：左侧表格树（Kind / Property Name / Span / Text），
/// 中间关系图（与表格、属性面板三方联动），右侧选中行属性。
/// 视图模式可在「表格 / 并排 / 关系图」间切换，分隔条可拖动。
/// </summary>
public partial class SyntaxTreeTableView : UserControl
{
    public static readonly DependencyProperty SnapshotProperty = DependencyProperty.Register(
        nameof(Snapshot),
        typeof(SyntaxTreeSnapshot),
        typeof(SyntaxTreeTableView),
        new PropertyMetadata(null, OnSnapshotChanged));

    private readonly HashSet<int> _expanded = [];
    private readonly SyntaxPaneParts _panes;
    private readonly DispatcherTimer _searchTimer;
    private SyntaxTreeIndex _index = new(null);
    private List<SyntaxRowView> _visible = [];
    private int? _selectedIndex;
    private bool _rebuilding;

    public SyntaxTreeTableView()
    {
        InitializeComponent();
        _panes = new SyntaxPaneParts(
            TableHost, GraphHost, TableSplitter, TableColumn, GraphColumn, TableSplitterColumn, Graph);
        Graph.ZoomChanged += OnGraphZoomChanged;
        GraphHost.IsVisibleChanged += OnGraphHostVisibilityChanged;

        // 每次重建都要重排表格并重建关系图；逐键重建在大语法树上会明显掉帧。
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            RebuildRows();
        };
    }

    public SyntaxTreeSnapshot? Snapshot
    {
        get => (SyntaxTreeSnapshot?)GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    /// <summary>选中行（或关系图节点）变化时抛出，携带该节点在源码中的区间，供编辑器高亮。</summary>
    public event EventHandler<SyntaxSpanSelection>? SpanSelected;

    private static void OnSnapshotChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SyntaxTreeTableView)d).LoadSnapshot();
}
