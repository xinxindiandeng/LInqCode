using System.Windows;
using System.Windows.Controls;

namespace LinqCode.UI.Results;

/// <summary>Syntax 面板三段布局涉及的控件引用，构造一次后反复复用。</summary>
internal sealed record SyntaxPaneParts(
    UIElement TableHost,
    UIElement GraphHost,
    UIElement TableSplitter,
    ColumnDefinition TableColumn,
    ColumnDefinition GraphColumn,
    ColumnDefinition TableSplitterColumn,
    SyntaxGraphView Graph);

/// <summary>
/// Syntax 面板的「表格 / 并排 / 关系图」切换：只做列宽与可见性调整，
/// 与业务状态无关，故独立成类，避免宿主代码里堆一串列宽魔数。
/// </summary>
internal static class SyntaxPaneLayout
{
    public const string Table = "table";
    public const string Split = "split";
    public const string Graph = "graph";

    public static void Apply(string mode, SyntaxPaneParts parts)
    {
        var showTable = mode != Graph;
        var showGraph = mode != Table;
        var split = showTable && showGraph;

        parts.TableHost.Visibility = showTable ? Visibility.Visible : Visibility.Collapsed;
        parts.GraphHost.Visibility = showGraph ? Visibility.Visible : Visibility.Collapsed;
        parts.TableSplitter.Visibility = split ? Visibility.Visible : Visibility.Collapsed;

        // 单栏模式把另一列压成 0，并清掉 MinWidth，否则最小宽度会顶住布局。
        parts.TableColumn.MinWidth = split ? 260 : 0;
        parts.GraphColumn.MinWidth = split ? 240 : 0;
        parts.TableColumn.Width = showTable ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        parts.GraphColumn.Width = showGraph ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        parts.TableSplitterColumn.Width = new GridLength(split ? 5 : 0);

        if (showGraph)
        {
            parts.Graph.FitToView();
        }
    }
}
