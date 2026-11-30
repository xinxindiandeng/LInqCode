using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartPainter
{
    // 图例与提示：图例排布、悬停提示文本、数值与锚点的解析。
    // ------------------------------------------------------------------ 图例

    /// <summary>图例：位置与文字全部来自布局，这里只负责落笔与灰化。</summary>
    /// <remarks>
    /// 排布（含换行、命中矩形）在 <see cref="ChartLegend.Arrange"/>，所以点图例的命中区与画出来的
    /// 色块是同一个矩形 —— 不会出现「看着在色块上，点下去没反应」。
    /// 隐藏项只降透明度、不移位：位置一变用户就找不到刚才点的那一项，也就点不回来了。
    /// </remarks>
    private static void PaintLegend(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string foreground)
    {
        foreach (var item in layout.LegendItems)
        {
            canvas.FillRect(
                item.SwatchX,
                item.SwatchY,
                ChartLegend.SwatchSize,
                ChartLegend.SwatchSize,
                ChartPalette.Pick(palette, item.SeriesIndex),
                item.Hidden ? 0.3 : 1,
                2);

            canvas.DrawText(
                item.Text,
                item.TextX,
                item.BaselineY,
                AxisFontSize,
                foreground,
                item.Hidden ? 0.4 : 0.85);
        }
    }

    // ------------------------------------------------------------------ 工具

    /// <summary>悬浮提示文案：系列（双轴要标出）· 分类：数值。三个出口共用一套措辞。</summary>
    /// <remarks>公开给界面自绘：悬浮卡与 SVG 的 <c>&lt;title&gt;</c> 必须一字不差，否则同一张图两处读法不同。</remarks>
    public static string? MarkerTooltip(ChartMarker? marker)
    {
        if (marker is null)
        {
            return null;
        }

        var name = string.IsNullOrWhiteSpace(marker.SeriesName)
            ? string.Empty
            : marker.SeriesName + (marker.Secondary ? ChartSvg.SecondarySuffix : string.Empty) + " · ";
        var label = string.IsNullOrWhiteSpace(marker.Label) ? string.Empty : marker.Label + "：";
        return name + label + FormatValue(marker.Value);
    }

    /// <summary>提示里的数值：最多两位小数、不带千分位，与纵轴刻度同口径。</summary>
    /// <remarks>公开给下钻用（<see cref="ChartDrillDown.InsertText"/>）：往编辑器里插的数值必须与图上读到的一字不差。</remarks>
    public static string FormatValue(double value) =>
        double.IsFinite(value) ? value.ToString("0.##", CultureInfo.InvariantCulture) : "0";

    private static ChartTextAnchor ParseAnchor(string? anchor) => anchor switch
    {
        "middle" => ChartTextAnchor.Middle,
        "end" => ChartTextAnchor.End,
        _ => ChartTextAnchor.Start,
    };
}
