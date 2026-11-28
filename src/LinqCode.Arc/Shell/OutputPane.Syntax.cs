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

public partial class OutputPane
{
    /// <summary>供冒烟脚本判断「关系图是否真画出了方框」。</summary>
    internal int GraphBoxCount => Graph.BoxCount;

    /// <summary>供截图脚本切到「关系图」单栏（等价于点工具条上那个按钮）。</summary>
    internal void ShowSyntaxGraphOnly() => GraphViewTab.IsChecked = true;

    /// <summary>关系图当前缩放倍数，验收报告里写出来，免得「图看着小」被误读成布局坏掉。</summary>
    internal double SyntaxGraphZoom => Graph.Zoom;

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
}
