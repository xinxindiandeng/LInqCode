using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>当前结果里的全部图表数据（按出现顺序）。</summary>
    public IReadOnlyList<ChartSpec> ChartsInResults()
    {
        var chunks = Chunks as IReadOnlyList<ResultChunk>
            ?? Chunks?.Cast<ResultChunk>().ToArray()
            ?? Array.Empty<ResultChunk>();
        var specs = new List<ChartSpec>();
        foreach (var chunk in chunks)
        {
            if (chunk.Kind == ResultPayloadKind.Chart && chunk.Chart is not null)
            {
                specs.Add(chunk.Chart);
            }
        }

        return specs;
    }

    /// <summary>
    /// 把结果里的图表导出成 SVG。
    /// </summary>
    /// <param name="targetPath">单张图时的完整路径；多张图时取它的目录与主干名，再补 <c>-01</c> 序号。</param>
    /// <returns>实际写出的文件路径。</returns>
    /// <remarks>
    /// 导多张而不是「让用户点选某一张」：结果页是 WebView 里的 HTML，点选要靠 DOM 命中回传坐标，
    /// 而这条链路一旦断掉就变成「点了没反应」。一次全导是确定行为，文件名带序号也便于按序贴文档。
    /// 内容一律走内核 <see cref="ChartExport"/>，与 Avalonia 端导出同一个字节序列。
    /// </remarks>
    public IReadOnlyList<string> ExportChartsSvg(string targetPath) =>
        ExportCharts(targetPath, ChartExportFormat.Svg);

    /// <summary>
    /// 把结果里的图表导出成文件（SVG 或 PNG）。
    /// </summary>
    /// <remarks>
    /// 两种格式共用「取图表 → 展开文件名 → 逐张写」这条路径，差别只在最后一步谁落笔：
    /// SVG 由内核直接写文本，PNG 交给 <see cref="ChartPngExporter"/> 用 WPF 的
    /// <c>RenderTargetBitmap</c> 光栅化。命名、尺寸、配色仍全部来自内核，因此与 Avalonia 端一致。
    /// </remarks>
    public IReadOnlyList<string> ExportCharts(string targetPath, ChartExportFormat format)
    {
        var specs = ChartsInResults();
        if (specs.Count == 0)
        {
            return [];
        }

        return format == ChartExportFormat.Png
            ? ChartPngExporter.WriteAll(specs, targetPath, ThemeManager.IsDark)
            : ChartExport.WriteAll(specs, targetPath, ThemeManager.IsDark);
    }

    /// <summary>
    /// 图表块渲染成内联 SVG。
    /// </summary>
    /// <remarks>
    /// WPF 的结果区是 WebView 里的 HTML 文档，插一段 SVG 就得到矢量图，
    /// 不用为了图表另开一个原生控件区（那会把「要么全表格、要么全 HTML」的现有分派逻辑打散）。
    /// 坐标来自内核 <c>ChartGeometry</c>，与 Avalonia 端自绘同源。
    /// </remarks>
    /// <param name="index">
    /// 本图在这一批结果里的序号（写入 <c>data-chart</c>，供点击/滚轮回传用）。
    /// 负值表示「不给交互编号」—— 离屏单测直接拼一段 HTML 时用，不需要脚本。
    /// </param>
    /// <param name="state">这张图当前的交互状态（隐藏/缩放）。<c>null</c> 为原始视图。</param>
    internal static void AppendChartHtml(
        StringBuilder builder,
        ResultChunk chunk,
        int index = -1,
        ChartViewState? state = null,
        bool? darkOverride = null)
    {
        // 图内已经画了标题就不再印一行 lp-title：同一句话上下各一遍，观感像重复渲染。
        if (!string.IsNullOrEmpty(chunk.Title) && string.IsNullOrWhiteSpace(chunk.Chart?.Title))
        {
            builder.Append("<div class=\"lp-title\">")
                .Append(WebUtility.HtmlEncode(chunk.Title))
                .Append("</div>");
        }

        // 验收落盘时要能钉住明暗：跟着运行环境的主题走，同一份证据在别人的机器上就是另一种配色。
        var dark = darkOverride ?? ThemeManager.IsDark;
        var svg = ChartSvg.Render(
            chunk.Chart,
            ChartWidth,
            ChartHeight,
            ChartPalette.For(dark),
            dark ? "#D4D4D4" : "#1F1F1F",
            dark ? "#1E1E1E" : "#FFFFFF",
            state);

        // data-w/data-h 给脚本换算坐标用：SVG 用 max-width:100% 缩放，鼠标坐标必须先还原成画布坐标，
        // 否则「点了图例没反应」在窗口宽度不同时表现还不一样。
        builder.Append("<div class=\"lp-chart\"")
            .Append(index >= 0 ? $" data-chart=\"{index}\"" : string.Empty)
            .Append($" data-w=\"{ChartWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"" +
                    $" data-h=\"{ChartHeight.ToString(System.Globalization.CultureInfo.InvariantCulture)}\">")
            .Append(svg)
            .Append("</div>");
    }

}
