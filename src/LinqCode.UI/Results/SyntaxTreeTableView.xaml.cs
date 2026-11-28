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

    private void LoadSnapshot()
    {
        _index = new SyntaxTreeIndex(Snapshot);
        _selectedIndex = null;
        _expanded.Clear();

        if (!_index.IsEmpty)
        {
            // 与参考程序一致：首次打开时整棵树展开，用户再按需折叠。
            foreach (var row in _index.Rows)
            {
                if (row.HasChildren)
                {
                    _expanded.Add(row.Index);
                }
            }
        }

        EmptyText.Visibility = _index.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        TruncatedBar.Visibility = _index.Truncated ? Visibility.Visible : Visibility.Collapsed;
        SearchInput.Text = string.Empty;
        _searchTimer.Stop();
        UpdateSummary();
        RebuildRows();
    }

    private void RebuildRows()
    {
        var rows = _index.Flatten(_expanded, IsRowVisible, SearchInput.Text);
        var visible = new List<SyntaxRowView>(rows.Count);
        foreach (var row in rows)
        {
            visible.Add(new SyntaxRowView(row, _expanded.Contains(row.Index)));
        }

        _visible = visible;
        _rebuilding = true;
        try
        {
            RowsList.ItemsSource = visible;
        }
        finally
        {
            _rebuilding = false;
        }

        RebuildGraph(rows);

        if (_selectedIndex is not { } selected)
        {
            ShowSelection(null);
            return;
        }

        var keep = visible.Find(item => item.Row.Index == selected);
        if (keep is null)
        {
            _selectedIndex = null;
            ShowSelection(null);
            return;
        }

        RowsList.SelectedItem = keep;
        RowsList.ScrollIntoView(keep);
        ShowSelection(keep);
    }

    private void RebuildGraph(IReadOnlyList<SyntaxRow> rows)
    {
        Graph.SetScene(_index.BuildGraph(rows, _expanded));
        GraphTitle.Text = _index.IsEmpty ? string.Empty : _index.Rows[0].DisplayKind;
        Graph.SelectedRowIndex = _selectedIndex ?? -1;
        UpdateZoomLabel();
    }

    private bool IsRowVisible(SyntaxRow row) => row.IsTrivia
        ? TriviaCheck.IsChecked == true
        : row.IsToken
            ? TokensCheck.IsChecked == true
            : NodesCheck.IsChecked == true;

    private void ToggleExpanded(int rowIndex)
    {
        if (!_expanded.Remove(rowIndex))
        {
            _expanded.Add(rowIndex);
        }

        RebuildRows();
    }

    private void SelectRow(int rowIndex)
    {
        var item = _visible.Find(view => view.Row.Index == rowIndex);
        if (item is null)
        {
            return;
        }

        _selectedIndex = rowIndex;
        RowsList.SelectedItem = item;
        RowsList.ScrollIntoView(item);
        ShowSelection(item);
    }

    private void ShowSelection(SyntaxRowView? node)
    {
        var visible = node is not null;
        InspectorPrompt.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        InspectorList.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        InspectorList.ItemsSource = node is null ? null : SyntaxDetail.BuildProperties(node.Row);
        PathList.ItemsSource = node is null ? null : SyntaxDetail.BuildPath(_index, node.Row.Index);
        Graph.SelectedRowIndex = node?.Row.Index ?? -1;

        SpanSelected?.Invoke(
            this,
            node is null
                ? SyntaxSpanSelection.None
                : new SyntaxSpanSelection(node.Row.Start, node.Row.Length, node.Row.DisplayKind));
    }

    private void UpdateSummary()
    {
        var stats = _index.GetStats();
        SummaryText.Text = LocalizationHub.Current?.Format(
                "Results.Syntax.Summary", stats.Nodes, stats.Tokens, stats.Trivia)
            ?? FormattableString.Invariant(
                $"{stats.Nodes} nodes · {stats.Tokens} tokens · {stats.Trivia} trivia");
    }

    private void UpdateZoomLabel() =>
        ZoomText.Text = Math.Round(Graph.Zoom * 100, MidpointRounding.AwayFromZero)
            .ToString(CultureInfo.InvariantCulture) + "%";

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        RebuildRows();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchInput.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || SearchInput.Text.Length == 0)
        {
            return;
        }

        SearchInput.Clear();
        e.Handled = true;
    }

    private void OnExpandAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in _index.Rows)
        {
            if (row.HasChildren && IsRowVisible(row))
            {
                _expanded.Add(row.Index);
            }
        }

        RebuildRows();
    }

    private void OnCollapseAllClick(object sender, RoutedEventArgs e)
    {
        _expanded.Clear();
        RebuildRows();
    }

    private void OnExpanderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: SyntaxRowView node })
        {
            return;
        }

        ToggleExpanded(node.Row.Index);
    }

    private void OnRowSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rebuilding)
        {
            return;
        }

        var node = RowsList.SelectedItem as SyntaxRowView;
        _selectedIndex = node?.Row.Index;
        ShowSelection(node);
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowsList.SelectedItem is not SyntaxRowView { Row.HasChildren: true } node)
        {
            return;
        }

        ToggleExpanded(node.Row.Index);
    }

    private void OnGraphNodeActivated(object? sender, SyntaxGraphNodeEventArgs e) => SelectRow(e.RowIndex);

    private void OnGraphNodeToggled(object? sender, SyntaxGraphNodeEventArgs e) => ToggleExpanded(e.RowIndex);

    private void OnPathSegmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int rowIndex })
        {
            SelectRow(rowIndex);
        }
    }

    private void OnViewModeChecked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || sender is not FrameworkElement { Tag: string mode })
        {
            return;
        }

        SyntaxPaneLayout.Apply(mode, _panes);
    }

    private void OnZoomInClick(object sender, RoutedEventArgs e) => Graph.ZoomIn();

    private void OnZoomOutClick(object sender, RoutedEventArgs e) => Graph.ZoomOut();

    private void OnFitClick(object sender, RoutedEventArgs e) => Graph.FitToView();

    private void OnGraphZoomChanged(object? sender, EventArgs e) => UpdateZoomLabel();

    private void OnGraphHostVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // 关系图在表格模式下不参与布局，切回来时按当前视口重新自适应。
        if (GraphHost.Visibility == Visibility.Visible)
        {
            Graph.FitToView();
        }
    }
}
