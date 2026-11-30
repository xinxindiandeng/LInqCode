using System.Globalization;

namespace LinqCode.Core.Charts;

/// <summary>
/// 图表绘制程序：一门心思把 <see cref="ChartLayout"/> 画到 <see cref="IChartCanvas"/> 上。
/// </summary>
/// <remarks>
/// 这里是<b>唯一一份画法</b>：结果页的内联 SVG、Avalonia 的自绘控件、两端导出的 PNG 都调它，
/// 因此「网格线透明度 0.14」「面积填充 18%」「漏斗段内白字」这类细节只写一遍。
/// 布局仍在 <see cref="ChartGeometry"/>（两端共用），本类只管顺序与样式。
/// <para>
/// 顺序有要求，不是随手排的：面积填充必须先于折线（线压在填充上才看得清边界）、
/// 雷达环上的数值必须最后画并垫底色（数据多边形会从数字上穿过去）、
/// 图例必须最后画（它排在最底下，前面的图元不该压到它）。
/// </para>
/// </remarks>
public static partial class ChartPainter
{
    /// <summary>纵轴/横轴/图例的字号（px）。</summary>
    public const double AxisFontSize = 10.5;

    /// <summary>标题字号。</summary>
    private const double TitleFontSize = 12.5;

    /// <summary>坐标轴名与空状态的透明度。</summary>
    private const double MutedOpacity = 0.7;

    /// <summary>
    /// 画一张图。<paramref name="foreground"/> 是文字与网格线颜色，<paramref name="background"/> 是画布底色。
    /// </summary>
    /// <remarks>
    /// 空数据不抛异常，画一句提示 —— 导出空图比导出异常堆栈有用。
    /// <para>
    /// <paramref name="emptyHint"/> / <paramref name="radarHint"/> 留空时用内核默认文案（中文），
    /// 界面需要跟随界面语言时由调用方传入自己的资源串：文案属于本地化层，不能写死在绘图程序里。
    /// </para>
    /// </remarks>
    public static void Paint(
        IChartCanvas canvas,
        ChartSpec? spec,
        IReadOnlyList<string> palette,
        string foreground,
        string background,
        string? emptyHint = null,
        string? radarHint = null,
        ChartViewState? state = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(palette);

        var normalized = ChartSpec.Normalize(spec);
        var layout = ChartGeometry.Compute(normalized, canvas.Width, canvas.Height, state);

        // 底色先铺满：导出的 PNG 不能是透明的，否则贴到深色页面上只剩线条。
        canvas.FillRect(0, 0, layout.Canvas.Width, layout.Canvas.Height, background);

        if (!string.IsNullOrWhiteSpace(normalized.Title))
        {
            canvas.DrawText(
                normalized.Title!,
                layout.Canvas.Width / 2,
                20,
                TitleFontSize,
                foreground,
                anchor: ChartTextAnchor.Middle,
                bold: true);
        }

        if (normalized.IsEmpty)
        {
            canvas.DrawText(
                emptyHint ?? ChartSvg.EmptyHint,
                layout.Canvas.Width / 2,
                layout.Canvas.Height / 2,
                12,
                foreground,
                0.65,
                ChartTextAnchor.Middle);
            return;
        }

        switch (layout.Kind)
        {
            case ChartKind.Pie:
                PaintPie(canvas, layout, palette, foreground);
                break;
            case ChartKind.Radar:
                PaintRadar(canvas, layout, palette, foreground, background, radarHint);
                break;
            case ChartKind.Funnel:
                PaintFunnel(canvas, layout, palette, background);
                break;
            default:
                PaintCartesian(canvas, layout, normalized, palette, foreground, background);
                break;
        }

        // 图例最后画：它排在最底下，雷达数值块 / 漏斗段都可能压到同一片像素。
        PaintLegend(canvas, layout, palette, foreground);
    }
}
