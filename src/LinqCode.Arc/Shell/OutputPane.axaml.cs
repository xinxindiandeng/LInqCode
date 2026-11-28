using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Platform;
using LinqCode.Arc.Rendering;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

/// <summary>
/// 输出面板的界面侧：只做「控件才能做的事」——建列、点表头排序、复制到剪贴板、弹保存对话框。
/// </summary>
/// <remarks>
/// 所有判断都在 <see cref="OutputPanelModel"/> 里：这里出现 <c>if (行数 &gt; 500)</c> 之类的逻辑就说明分层又破了。
/// 表格列是动态的（列名来自结果），所以没法在 XAML 里静态声明，只能在 <see cref="BuildColumns"/> 里按需建。
/// </remarks>
public partial class OutputPane : UserControl
{
    private OutputPanelModel? _output;
    private bool _syncingSyntaxRows;

    public OutputPane()
    {
        InitializeComponent();

        // 表头点击排序：默认排序会去动 ItemsSource（一个只读的分页切片），
        // 所以接管掉，交给服务层在「全量行」上排，翻页才不会错位。
        ResultsGrid.Sorting += OnGridSorting;
        ResultsGrid.KeyDown += OnGridKeyDown;

        // 关系图只发「用户点了谁」，选中/折叠一律回到服务层，避免图和表各存一份状态。
        // 结果区自己吃方向键/翻页键：菜单里那 10 条与这里必须滚得一样远（同一份 ResultScroll 语义）。
        // 挂在隧道阶段而不是 KeyDown 冒泡：ScrollViewer 内建翻页会先按「一整屏」滚一次并标记已处理，
        // 等冒泡到我们这儿偏移量已经变了 —— 实测原生 PageDown 滚 271px，菜单滚 251px
        // （251 = 视口 271 − 一行 20，留一行重叠才不会丢接续点）。隧道先手才能把两个距离对齐。
        ResultsScroll.AddHandler(
            KeyDownEvent,
            OnResultsScrollKeyDown,
            RoutingStrategies.Tunnel);

        Graph.NodeActivated += (_, row) => _output?.Syntax.SelectRow(row);
        Graph.NodeToggled += (_, row) => _output?.Syntax.Toggle(row);
        Graph.ZoomChanged += (_, _) => UpdateZoomText();

        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>供冒烟脚本判断「表格是否真的建好列了」。</summary>
    internal int ColumnCount => ResultsGrid.Columns.Count;

    /// <summary>供冒烟脚本取当前数据源行数（证明分页切片进了表格）。</summary>
    internal int RowCount => ResultsGrid.ItemsSource is IEnumerable<GridRow> rows ? rows.Count() : 0;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_output is not null)
        {
            _output.Pager.PropertyChanged -= OnPagerChanged;
            _output.Inspection.PropertyChanged -= OnInspectionChanged;
            _output.Syntax.PropertyChanged -= OnSyntaxChanged;
            _output.Syntax.SelectionChanged -= OnSyntaxSelectionMoved;
            _output.Debug.PropertyChanged -= OnDebugChanged;
            _output.Results.CollectionChanged -= OnResultsCollectionChanged;
            _output.PropertyChanged -= OnOutputPropertyChanged;
        }

        _output = DataContext as OutputPanelModel;
        if (_output is null)
        {
            ResultsGrid.Columns.Clear();
            ResultsGrid.ItemsSource = null;
            Graph.SetNodes([]);
            return;
        }

        _output.Pager.PropertyChanged += OnPagerChanged;
        _output.Inspection.PropertyChanged += OnInspectionChanged;
        _output.Syntax.PropertyChanged += OnSyntaxChanged;
        _output.Syntax.SelectionChanged += OnSyntaxSelectionMoved;
        _output.Debug.PropertyChanged += OnDebugChanged;
        _output.Results.CollectionChanged += OnResultsCollectionChanged;
        _output.PropertyChanged += OnOutputPropertyChanged;
        ResultsGrid.ItemsSource = _output.Pager.PageRows;
        BuildColumns();
        ApplyPaneVisibility();
        Graph.SetNodes(_output.Syntax.GraphNodes);
        Graph.SelectedRowIndex = _output.Syntax.SelectedRowIndex;
        UpdateZoomText();
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;
}
