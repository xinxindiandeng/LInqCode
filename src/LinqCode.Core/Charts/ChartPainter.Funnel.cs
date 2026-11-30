using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartPainter
{
    // 漏斗图：逐级收窄的梯形与居中文字。
    // ------------------------------------------------------------------ 漏斗图

    /// <summary>漏斗图：每段一个梯形，段内写「阶段 + 数值」，悬停给出系列与占比。</summary>
    /// <remarks>
    /// 段内文字用固定白字：底色是系列色（两套主题都已保证是饱和色），
    /// 用前景色会出现深色主题下白字、浅色主题下深字压在彩色块上的两种观感，图例也就对不上。
    /// </remarks>
    private static void PaintFunnel(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string background)
    {
        foreach (var step in layout.FunnelSteps)
        {
            if (step.Points.Count < 4)
            {
                continue;
            }

            var color = ChartPalette.Pick(palette, step.Index);
            var marker = layout.Markers.FirstOrDefault(m => m.SeriesIndex == step.Index);
            canvas.FillPolygon(step.Points, color, 1, background, 1, MarkerTooltip(marker));

            // 文字宽度按梯形窄边算：宁可截断，也不要文字溢出到背景上。
            var topWidth = step.Points[1].X - step.Points[0].X;
            var bottomWidth = step.Points[2].X - step.Points[3].X;
            var chars = (int)Math.Floor(Math.Min(topWidth, bottomWidth) / 7.0);
            var value = FormatValue(step.Value);
            var body = chars < 4
                ? value
                : ChartSvg.Truncate(step.Label, Math.Min(chars - 2, ChartSvg.MaxLabelChars)) + "  " + value;
            var centerY = (step.Points[0].Y + step.Points[3].Y) / 2;

            canvas.DrawText(
                body,
                step.Points[0].X + (topWidth / 2),
                centerY + 3.5,
                AxisFontSize,
                "#FFFFFF",
                1,
                ChartTextAnchor.Middle,
                true);
        }
    }
}
