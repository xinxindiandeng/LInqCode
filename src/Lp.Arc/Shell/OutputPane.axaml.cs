using System.ComponentModel;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Lp.Arc.Localization;
using Lp.Arc.Platform;
using Lp.Arc.Services.Debugging;
using Lp.Arc.Services.Output;
using Lp.Arc.Services.Results;
using Lp.Localization;

namespace Lp.Arc.Shell;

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
        Graph.NodeActivated += (_, row) => _output?.Syntax.SelectRow(row);
        Graph.NodeToggled += (_, row) => _output?.Syntax.Toggle(row);
        Graph.ZoomChanged += (_, _) => UpdateZoomText();

        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>供冒烟脚本判断「表格是否真的建好列了」。</summary>
    internal int ColumnCount => ResultsGrid.Columns.Count;

    /// <summary>供冒烟脚本取当前数据源行数（证明分页切片进了表格）。</summary>
    internal int RowCount => ResultsGrid.ItemsSource is IEnumerable<GridRow> rows ? rows.Count() : 0;

    /// <summary>供冒烟脚本判断「关系图是否真画出了方框」。</summary>
    internal int GraphBoxCount => Graph.BoxCount;

    /// <summary>供截图脚本切到「关系图」单栏（等价于点工具条上那个按钮）。</summary>
    internal void ShowSyntaxGraphOnly() => GraphViewTab.IsChecked = true;

    /// <summary>关系图当前缩放倍数，验收报告里写出来，免得「图看着小」被误读成布局坏掉。</summary>
    internal double SyntaxGraphZoom => Graph.Zoom;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_output is not null)
        {
            _output.Pager.PropertyChanged -= OnPagerChanged;
            _output.Inspection.PropertyChanged -= OnInspectionChanged;
            _output.Syntax.PropertyChanged -= OnSyntaxChanged;
            _output.Syntax.SelectionChanged -= OnSyntaxSelectionMoved;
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
        ResultsGrid.ItemsSource = _output.Pager.PageRows;
        BuildColumns();
        ApplyPaneVisibility();
        Graph.SetNodes(_output.Syntax.GraphNodes);
        Graph.SelectedRowIndex = _output.Syntax.SelectedRowIndex;
        UpdateZoomText();
    }

    private void OnSyntaxChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_output is null)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(SyntaxTableModel.GraphNodes):
                Graph.SetNodes(_output.Syntax.GraphNodes);
                break;

            case nameof(SyntaxTableModel.Rows):
                // 整表替换后 ListBox 的选中项会先被清空再重建；等布局跑完再把模型里的选中补回去。
                Dispatcher.UIThread.Post(ApplySyntaxSelection, DispatcherPriority.Background);
                break;

            case nameof(SyntaxTableModel.SelectedRowIndex):
                Graph.SelectedRowIndex = _output.Syntax.SelectedRowIndex;
                Dispatcher.UIThread.Post(ApplySyntaxSelection, DispatcherPriority.Background);
                break;

            default:
                break;
        }
    }

    /// <summary>把模型里的选中行补给表格（只在真不一致时写，避免又触发一次选中事件）。</summary>
    private void ApplySyntaxSelection()
    {
        var syntax = _output?.Syntax;
        if (syntax is null)
        {
            return;
        }

        var position = -1;
        for (var index = 0; index < syntax.Rows.Count; index++)
        {
            if (syntax.Rows[index].Index == syntax.SelectedRowIndex)
            {
                position = index;
                break;
            }
        }

        if (SyntaxList.SelectedIndex == position)
        {
            return;
        }

        _syncingSyntaxRows = true;
        try
        {
            SyntaxList.SelectedIndex = position;
            if (position >= 0)
            {
                SyntaxList.ScrollIntoView(position);
            }
        }
        finally
        {
            _syncingSyntaxRows = false;
        }
    }

    private void UpdateZoomText() =>
        ZoomText.Text = Math.Round(Graph.Zoom * 100, MidpointRounding.AwayFromZero)
            .ToString(CultureInfo.InvariantCulture) + "%";

    private void OnPagerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GridPager.PageRows):
                // 换页不重建列：列是列的，行是行的，重建会让列宽和用户拖动过的位置全丢。
                ResultsGrid.ItemsSource = _output?.Pager.PageRows;
                break;
            case nameof(GridPager.Source):
                ResultsGrid.ItemsSource = _output?.Pager.PageRows;
                BuildColumns();
                break;
            default:
                break;
        }
    }

    private void OnInspectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(InspectionModel.ShowCSharp):
                ApplyPaneVisibility();
                break;

            case nameof(InspectionModel.ShowNative):
                ApplyPaneVisibility();
                if (_output?.Inspection is { ShowNative: true, HasNativeInspection: false })
                {
                    // 初次载入没打开原生栏时不会去起宿主；用户这时勾上才补一次。
                    _ = _output.Inspection.LoadNativeAsync();
                }

                break;

            case nameof(InspectionModel.CSharpLines) or nameof(InspectionModel.IlLines)
                or nameof(InspectionModel.NativeLines):
                // 行集合是整表替换的：ListBox 重建 ItemsSource 时会把 SelectedIndex 复位成 -1，
                // 而复位发生在绑定重建之后，模型那次「选中第 0 行」的通知已经被吞掉
                // （症状：C# 栏有高亮，IL 栏没有）。等这一轮布局跑完再补一次。
                Dispatcher.UIThread.Post(ApplySelection, DispatcherPriority.Background);
                break;

            default:
                break;
        }
    }

    /// <summary>把模型里的三个选中索引补给三个列表（只在真不一致时写，避免自我触发）。</summary>
    private void ApplySelection()
    {
        var inspection = _output?.Inspection;
        if (inspection is null)
        {
            return;
        }

        if (CSharpList.SelectedIndex != inspection.SelectedCSharpIndex)
        {
            CSharpList.SelectedIndex = inspection.SelectedCSharpIndex;
            ScrollToSelection(CSharpList, inspection.SelectedCSharpIndex);
        }

        if (IlList.SelectedIndex != inspection.SelectedIlIndex)
        {
            IlList.SelectedIndex = inspection.SelectedIlIndex;
            ScrollToSelection(IlList, inspection.SelectedIlIndex);
        }

        if (NativeList.SelectedIndex != inspection.SelectedNativeIndex)
        {
            NativeList.SelectedIndex = inspection.SelectedNativeIndex;
            ScrollToSelection(NativeList, inspection.SelectedNativeIndex);
        }
    }

    /// <summary>跨方法同步时目标行可能在视口外，跟着滚过去才看得到「三栏对齐」。</summary>
    private static void ScrollToSelection(ListBox list, int index)
    {
        if (index >= 0)
        {
            list.ScrollIntoView(index);
        }
    }

    /// <summary>
    /// 按结果列建列。
    /// </summary>
    /// <remarks>
    /// 列宽跟着 WPF 版走：<b>行数 ≤200 用 Auto（按内容量）</b>，否则固定 140 —— 大结果集里
    /// 每列都去量一遍内容会把首次显示拖成几秒。服务层的 <c>GridColumn.Width</c> 是给
    /// HTML 表格那条路估算的（最小 48），直接拿来当 DataGrid 列宽会把「序号」这类
    /// 两个汉字的表头截成「序」（Fluent 表头自带左右内边距），截图里一眼就能看出来。
    /// <para>
    /// 单元格用 <see cref="FuncDataTemplate{T}"/> 而不是绑定表达式：行是「字符串数组」，
    /// 绑定路径要写成索引器（<c>[0]</c>），既依赖控件的路径解析又难排错；闭包捕获列号最直接。
    /// </para>
    /// </remarks>
    private void BuildColumns()
    {
        ResultsGrid.Columns.Clear();
        var grid = _output?.Pager.Source;
        if (grid is null)
        {
            return;
        }

        var width = _output!.Pager.TotalRows <= 200
            ? DataGridLength.Auto
            : new DataGridLength(140);

        for (var index = 0; index < grid.Columns.Count; index++)
        {
            var columnIndex = index;
            ResultsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = grid.Columns[index].Header,
                Width = width,
                MinWidth = 56,
                MaxWidth = 520,
                CanUserSort = true,
                CellTemplate = new FuncDataTemplate<GridRow>((row, _) =>
                {
                    var text = new TextBlock
                    {
                        Text = row is null ? string.Empty : GridText.CellText(row, columnIndex),
                        FontSize = 12,
                        Margin = new Thickness(8, 0),
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                    };
                    ToolTip.SetTip(text, text.Text);
                    return text;
                }, supportsRecycling: true),
            });
        }
    }

    private void OnGridSorting(object? sender, DataGridColumnEventArgs e)
    {
        // 接管默认排序：让它排「全量行」，而不是排当前这一页的切片。
        e.Handled = true;
        if (_output is null || e.Column is null)
        {
            return;
        }

        _output.Pager.SortBy(e.Column.DisplayIndex);
        ResultsGrid.ItemsSource = _output.Pager.PageRows;

        var direction = Loc?[_output.Pager.SortDescending ? "Grid.SortDescending" : "Grid.SortAscending"]
            ?? (_output.Pager.SortDescending ? "降序" : "升序");
        _output.GridStatusText = Loc?.Format("Grid.SortedBy", e.Column.Header, direction)
            ?? $"按「{e.Column.Header}」{direction}排序（当前页）";
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            CopySelection();
            e.Handled = true;
        }
    }

    /// <summary>AI 输入框：Ctrl+Enter 发送，普通回车留给换行。</summary>
    private void OnAiInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _output?.Ai?.SendCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnCopyClick(object? sender, RoutedEventArgs e) => CopySelection();

    /// <summary>复制选中行；没有选中就复制当前页（与 WPF 版一致）。</summary>
    private void CopySelection()
    {
        if (_output is null)
        {
            return;
        }

        var selected = ResultsGrid.SelectedItems?.OfType<GridRow>().ToArray();
        var rows = selected is { Length: > 0 } ? selected : null;
        var text = _output.Pager.ToTsv(rows);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        new AvaloniaClipboardBackend().SetText(text);
        var count = rows?.Length ?? _output.Pager.PageRows.Count;
        _output.GridStatusText = Loc?.Format("Grid.CopiedRows", count) ?? $"已复制 {count} 行";
    }

    private async void OnExportCsvClick(object? sender, RoutedEventArgs e)
    {
        if (_output is null)
        {
            return;
        }

        try
        {
            var top = TopLevel.GetTopLevel(this);
            if (top is null)
            {
                return;
            }

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc?["Grid.ExportCsv"] ?? "导出 CSV",
                SuggestedFileName = "results.csv",
                DefaultExtension = "csv",
                FileTypeChoices =
                [
                    new FilePickerFileType(Loc?["Grid.FileTypeCsv"] ?? "CSV 文件") { Patterns = ["*.csv"] },
                    new FilePickerFileType(Loc?["Grid.FileTypeAll"] ?? "所有文件") { Patterns = ["*"] },
                ],
            }).ConfigureAwait(true);

            if (file is null)
            {
                return;
            }

            var selected = ResultsGrid.SelectedItems?.OfType<GridRow>().ToArray();
            var rows = selected is { Length: > 0 } ? selected : null;
            var csv = _output.Pager.ToCsv(rows);

            await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
            // UTF-8 带 BOM：Excel 直接双击打开才不会把中文读成乱码。
            await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            await writer.WriteAsync(csv).ConfigureAwait(true);
            await writer.FlushAsync().ConfigureAwait(true);

            var count = rows?.Length ?? _output.Pager.PageRows.Count;
            _output.GridStatusText = Loc?.Format("Grid.ExportedRows", count, file.Name)
                ?? $"已导出 {count} 行到 {file.Name}";
        }
#pragma warning disable CA1031 // 用户选了只读位置、磁盘满、格式不支持：都只该写一行提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _output.GridStatusText = Loc?.Format("Grid.ExportFailed", ex.Message) ?? $"导出失败：{ex.Message}";
        }
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    /// <summary>
    /// 三栏的显示/隐藏。列宽收成 0 而不是只把控件藏起来：
    /// 藏了控件但列还在，右边会留一块空白，看起来像加载失败。
    /// </summary>
    private void ApplyPaneVisibility()
    {
        if (_output is null)
        {
            return;
        }

        var showCSharp = _output.Inspection.ShowCSharp;
        var showNative = _output.Inspection.ShowNative;

        CSharpPane.IsVisible = showCSharp;
        CSharpSplitter.IsVisible = showCSharp && showNative;
        NativePane.IsVisible = showNative;
        NativeSplitter.IsVisible = showCSharp && showNative;

        PaneGrid.ColumnDefinitions[0].Width = showCSharp ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        PaneGrid.ColumnDefinitions[1].Width = showCSharp && showNative ? new GridLength(5) : new GridLength(0);
        PaneGrid.ColumnDefinitions[2].Width = showCSharp && showNative
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0);
        PaneGrid.ColumnDefinitions[3].Width = showCSharp && showNative ? new GridLength(5) : new GridLength(0);
        PaneGrid.ColumnDefinitions[4].Width = showNative ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        // 只剩一栏时它要占满：中间那栏的 * 已经归零，左边那栏自然撑开。
        if (showCSharp && !showNative)
        {
            PaneGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        }

        if (showNative && !showCSharp)
        {
            PaneGrid.ColumnDefinitions[4].Width = new GridLength(1, GridUnitType.Star);
        }
    }

    /// <summary>
    /// 表格选中变化 → 服务层。
    /// </summary>
    /// <remarks>
    /// 整表替换（折叠/搜索/重新解析）时 ListBox 会先抛一次「选中项为空」，
    /// 这时不能顺手清掉模型里的选中：只要那一行还在新表里，就只是绑定重建的中间态。
    /// </remarks>
    private void OnSyntaxSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSyntaxRows || _output is null)
        {
            return;
        }

        if (SyntaxList.SelectedItem is SyntaxRowView row)
        {
            _output.Syntax.SelectRow(row.Index);
            return;
        }

        var selected = _output.Syntax.SelectedRowIndex;
        if (selected >= 0)
        {
            foreach (var candidate in _output.Syntax.Rows)
            {
                if (candidate.Index == selected)
                {
                    return;
                }
            }
        }

        _output.Syntax.ClearSelection();
    }

    /// <summary>双击行：展开或折叠子树（单击只选中，与表格的通用习惯一致）。</summary>
    private void OnSyntaxRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_output is null || SyntaxList.SelectedItem is not SyntaxRowView { HasChildren: true } row)
        {
            return;
        }

        _output.Syntax.Toggle(row.Index);
    }

    private void OnSyntaxExpanderClick(object? sender, RoutedEventArgs e)
    {
        if (_output is null || sender is not Control { DataContext: SyntaxRowView row })
        {
            return;
        }

        _output.Syntax.Toggle(row.Index);
        e.Handled = true;
    }

    /// <summary>路径栏的任一级：跳到那个祖先节点。</summary>
    private void OnPathSegmentClick(object? sender, RoutedEventArgs e)
    {
        if (_output is not null && sender is Control { Tag: int rowIndex })
        {
            _output.Syntax.SelectRow(rowIndex);
        }
    }

    private void OnSyntaxModeChecked(object? sender, RoutedEventArgs e)
    {
        // 初始化阶段 RadioButton 会因为 IsChecked="True" 触发一次，那时命名的列还没全部就绪；
        // 取消勾选也会走这个事件（同组里另一个被选中），所以只在勾上时应用。
        if (!IsInitialized || sender is not RadioButton { IsChecked: true, Tag: string mode })
        {
            return;
        }

        ApplySyntaxMode(mode);
    }

    /// <summary>
    /// 表格 / 并排 / 关系图三种版式：只改列宽与可见性，数据一行不动。
    /// </summary>
    /// <remarks>
    /// 单栏模式必须把另一列压成 0 并清掉 <c>MinWidth</c>：只把控件藏起来的话，
    /// 它那一列还占着半个屏幕，看起来像渲染失败。
    /// </remarks>
    private void ApplySyntaxMode(string mode)
    {
        var showTable = !string.Equals(mode, "graph", StringComparison.Ordinal);
        var showGraph = !string.Equals(mode, "table", StringComparison.Ordinal);
        var split = showTable && showGraph;

        TableHost.IsVisible = showTable;
        GraphHost.IsVisible = showGraph;
        TableSplitter.IsVisible = split;

        // 列定义没有 x:Name（Avalonia 的命名只给控件生成字段），按顺序取。
        var columns = SyntaxContentGrid.ColumnDefinitions;
        columns[0].MinWidth = split ? 260 : 0;
        columns[2].MinWidth = split ? 240 : 0;
        columns[0].Width = showTable ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        columns[1].Width = new GridLength(split ? 5 : 0);
        columns[2].Width = showGraph ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        if (showGraph)
        {
            Graph.FitToView();
        }
    }

    private void OnZoomInClick(object? sender, RoutedEventArgs e) => Graph.ZoomIn();

    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => Graph.ZoomOut();

    private void OnFitClick(object? sender, RoutedEventArgs e) => Graph.FitToView();

    /// <summary>关系图节点的选中由服务层广播，这里只负责把表格滚到那一行。</summary>
    private void OnSyntaxSelectionMoved(object? sender, int rowIndex)
    {
        if (rowIndex >= 0)
        {
            Dispatcher.UIThread.Post(ApplySyntaxSelection, DispatcherPriority.Background);
        }
    }

    // ------------------------------------------------------------------ 调试面板

    private void OnBreakpointDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ArcBreakpointItem breakpoint })
        {
            _output?.Debug.ActivateBreakpoint(breakpoint);
        }
    }

    private void OnFrameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ArcDebugFrame frame })
        {
            _output?.Debug.ActivateFrame(frame);
        }
    }

    private void OnRemoveBreakpointClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ArcBreakpointItem breakpoint })
        {
            _output?.Debug.RemoveBreakpointCommand.Execute(breakpoint.Line);
        }
    }
}
