using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    /// <summary>离屏验收：执行一条滚动命令（与菜单走同一个方法）。</summary>
    internal void ScrollResultsForVerification(LinqCode.Core.Results.ResultScrollAction action) =>
        ActiveOutputPane()?.ScrollResults(action);

    /// <summary>离屏验收：当前结果区的滚动偏移。</summary>
    internal (double X, double Y) SelectedOutputScrollOffset() =>
        ActiveOutputPane()?.ScrollOffset() ?? (0, 0);

    /// <summary>离屏验收：当前结果面板里的第 <paramref name="block"/> 张图表控件。</summary>
    private Controls.ChartView? ChartForVerification(int block)
    {
        var charts = ActiveOutputPane()?.GetVisualDescendants().OfType<Controls.ChartView>().ToList();
        return charts is not null && block >= 0 && block < charts.Count ? charts[block] : null;
    }

    /// <summary>离屏验收：点第 <paramref name="block"/> 张图的第 <paramref name="legendIndex"/> 个图例。</summary>
    internal bool ToggleChartLegendForVerification(int block, int legendIndex)
    {
        var chart = ChartForVerification(block);
        if (chart?.LegendCenter(legendIndex) is not { } point)
        {
            return false;
        }

        return chart.ClickAt(point.X, point.Y);
    }

    /// <summary>离屏验收：在第 <paramref name="block"/> 张图上滚 <paramref name="steps"/> 格。</summary>
    internal void ZoomChartForVerification(int block, int steps)
    {
        var chart = ChartForVerification(block);
        if (chart is null)
        {
            return;
        }

        // 锚点取绘图区中间：与真实滚轮一致（真实场景里鼠标在哪儿就用哪儿，这里只为可复现）。
        var anchorY = chart.Bounds.Height / 2;
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            chart.WheelAt(chart.Bounds.Width / 2, anchorY, steps > 0 ? 1 : -1);
        }
    }

    /// <summary>离屏验收：复位第 <paramref name="block"/> 张图（清隐藏、缩放回 1）。</summary>
    internal void ResetChartForVerification(int block) => ChartForVerification(block)?.ResetView();

    /// <summary>离屏验收：读回状态 —— 只拍图分不清「线被藏了」与「线没画出来」。</summary>
    internal (int Hidden, double Zoom) ChartStateForVerification(int block) =>
        ChartForVerification(block) is { } chart ? (chart.HiddenSeriesCount, chart.ZoomLevel) : (0, 1);

    /// <summary>
    /// 图表下钻：把点中的数据点带到编辑器（分类 → 字符串字面量；Ctrl+点击 → 数值）。
    /// </summary>
    /// <remarks>
    /// 事件只说明「点中了哪个点」，落在哪个编辑器由这里决定：必须是<b>当前可见</b>的文档面板，
    /// 分屏时右侧是输出面板、标签也能左右各开一个文档，写错地方用户会以为插入丢了。
    /// </remarks>
    private void OnChartPointActivated(object? sender, Controls.ChartPointActivatedEventArgs e)
    {
        if (ActiveDocumentPane() is not { } pane || !pane.InsertAtCaret(e.Text))
        {
            return;
        }

        _shell?.Documents.SelectedDocument?.ShowStatusHint(
            ArcLocalizationHub.Current?.Format("Chart.DrillDown", e.Description)
            ?? $"已把 {e.Description} 插入编辑器");
    }

    /// <summary>离屏验收：点第 <paramref name="block"/> 张图的第 <paramref name="markerIndex"/> 个数据点。</summary>
    /// <returns>点中的点、应插入的文本、以及插件后光标行的实际内容 —— 只看截图分不清「插进去了」与「点了没反应」。</returns>
    internal (string? Marker, string Text, int CaretLine, string Line) DrillChartPointForVerification(
        int block,
        int markerIndex,
        LinqCode.Core.Charts.ChartInsertKind kind = LinqCode.Core.Charts.ChartInsertKind.Label)
    {
        if (ChartForVerification(block) is not { } chart
            || chart.MarkerAt(markerIndex) is not { } marker
            || !chart.ActivatePoint(marker.X, marker.Y, kind))
        {
            return (null, string.Empty, 0, string.Empty);
        }

        Dispatcher.UIThread.RunJobs();
        var pane = ActiveDocumentPane();
        return (marker.SeriesName + " · " + marker.Label,
            LinqCode.Core.Charts.ChartDrillDown.InsertText(marker, kind),
            pane?.CaretLine ?? 0,
            pane?.CaretLineText ?? string.Empty);
    }

    /// <summary>离屏验收：撤销一步（下钻插入是一次撤销组，撤销后文档必须回到插入前）。</summary>
    internal void UndoEditorForVerification() => ActiveDocumentPane()?.Undo();

    /// <summary>离屏验收：光标所在行的文本。</summary>
    internal string CaretLineForVerification() => ActiveDocumentPane()?.CaretLineText ?? string.Empty;

    /// <summary>离屏验收：把焦点交给结果区（等价于「执行结束后自动聚焦」那一步）。</summary>
    internal bool FocusResultsForVerification() => ActiveOutputPane()?.FocusResults() ?? false;

    /// <summary>离屏验收：结果区是否真的持有键盘焦点 —— 只看偏移量分不清「键没生效」与「焦点在别处」。</summary>
    internal bool ResultsFocusForVerification => ActiveOutputPane()?.ResultsHaveFocus ?? false;

    /// <summary>离屏验收：跳过文件对话框，直接把图表导出到指定路径。</summary>
    internal IReadOnlyList<string> ExportChartsForVerification(
        string targetPath,
        LinqCode.Core.Charts.ChartExportFormat format = LinqCode.Core.Charts.ChartExportFormat.Svg) =>
        ActiveOutputPane()?.ExportChartsTo(targetPath, format) ?? [];

    /// <summary>当前可见文档的编辑器面板；编辑 / 查找 / 转到行都作用在它身上。</summary>
    private DocumentPane? ActiveDocumentPane() =>
        this.GetVisualDescendants().OfType<DocumentPane>().FirstOrDefault(pane => pane.IsVisible);

    /// <summary>
    /// 当前标签的输出表格列数/行数。冒烟与截图脚本用它证明「动态列真的建出来了」——
    /// 一个空表格看起来和「列没建成」一模一样，只有数字不会骗人。
    /// </summary>
    internal (int Columns, int Rows) SelectedOutputGrid() =>
        ActiveOutputPane() is { } output ? (output.ColumnCount, output.RowCount) : (0, 0);

    /// <summary>截图脚本用：在当前标签按替换模式打开查找条并填词，返回命中数。</summary>
    internal int OpenFindBarForVerification(string query, string replacement) =>
        ActiveDocumentPane()?.SeedFindForVerification(query, replacement) ?? 0;

    /// <summary>截图脚本用：输出当前编辑器的尺寸与文本量（布局快照，出问题时写在日志里）。</summary>
    internal string DescribeEditorForVerification() =>
        ActiveDocumentPane()?.DescribeEditorLayout() ?? "(无面板)";

    /// <summary>截图脚本用：当前编辑器是否「可见有文本但视口 0 行」—— 布局压塌的判据。</summary>
    internal bool EditorViewportIsCollapsed() => ActiveDocumentPane()?.EditorViewportCollapsed ?? false;

    /// <summary>
    /// 截图脚本用：临时改结果区行高。
    /// 默认 320px 放不下一张图加一张图，验收时调高才能在一张截图里看到多种图形；
    /// 只为离屏验收存在，正常交互仍由分隔条拖动。
    /// </summary>
    internal void SetResultsHeightForVerification(double height) =>
        ActiveDocumentPane()?.SetResultsHeightForVerification(height);

    /// <summary>截图脚本用：关闭查找条。</summary>
    internal void CloseFindBarForVerification() => ActiveDocumentPane()?.CloseFindForVerification();

    /// <summary>
    /// 截图脚本用：当前编辑器实际生效的缩进设置。设置弹窗改的是壳层状态，
    /// 真正落到 AvaloniaEdit 的是 <c>TextEditorOptions</c>，两者之间漏接时界面毫无反应。
    /// </summary>
    internal (int TabSize, bool UseSpaces) SelectedEditorIndent() =>
        ActiveDocumentPane()?.IndentOptions ?? (0, false);

    /// <summary>
    /// 截图脚本用：把第一个图表块的悬浮提示打在它的第一个数据点上。
    /// </summary>
    /// <remarks>
    /// headless 平台没有真实指针，但真实鼠标与这里走的是同一条 <c>HoverAt</c>；
    /// 返回文案而不是布尔值，是为了把「提示内容」写进日志，防止图上出现一张空框也算通过。
    /// </remarks>
    internal (string? Text, double X, double Y)? HoverFirstChartMarkerForVerification() =>
        ActiveChartView()?.HoverFirstMarker();

    /// <summary>当前标签里第一个次轴数据点的提示（双轴图的右轴刻度算错时，提示会落到别处）。</summary>
    internal (string? Text, double X, double Y)? HoverSecondaryChartMarkerForVerification() =>
        ActiveChartView()?.HoverSecondaryMarker();

    private LinqCode.Arc.Controls.ChartView? ActiveChartView() =>
        // 必须限定在「当前可见的那个文档面板」里：其它标签的面板仍在可视树上（只是祖先被隐藏），
        // 直接全树找会拿到别的标签的图，日志里写的是一张图的提示、截图拍的是另一张，两边都"成功"。
        ActiveDocumentPane()?
            .GetVisualDescendants()
            .OfType<LinqCode.Arc.Controls.ChartView>()
            .FirstOrDefault(chart => chart.IsEffectivelyVisible);

    /// <summary>当前标签的语法关系图画出了几个方框。0 说明图是空的（数据没进去或布局没跑）。</summary>
    internal int SelectedSyntaxGraphBoxes() => ActiveOutputPane()?.GraphBoxCount ?? 0;

    /// <summary>把当前标签的语法页切到「关系图」单栏（截图脚本用来拍清楚图本身）。</summary>
    internal void ShowSyntaxGraphOnly() => ActiveOutputPane()?.ShowSyntaxGraphOnly();

    /// <summary>语法关系图当前缩放倍数。</summary>
    internal double SelectedSyntaxGraphZoom() => ActiveOutputPane()?.SyntaxGraphZoom ?? 0;

}
