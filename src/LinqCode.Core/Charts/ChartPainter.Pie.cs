using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartPainter
{
    // 饼/环图：扇形与标签位置。
    // ------------------------------------------------------------------ 饼图

    private static void PaintPie(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string foreground)
    {
        var (cx, cy, radius) = ChartGeometry.PieCircle(layout);
        foreach (var slice in layout.Slices)
        {
            var color = ChartPalette.Pick(palette, slice.SeriesIndex);

            // 100% 时一整圈：任何绘制端的圆弧都得靠「起点终点重合」凑，必然画不出来，
            // 所以这里直接换成整圆，而不是交给设备各自处理边界。
            if (slice.SweepAngle >= 359.999)
            {
                canvas.FillCircle(cx, cy, radius, color);
                continue;
            }

            canvas.FillPie(
                cx,
                cy,
                radius,
                slice.StartAngle,
                slice.SweepAngle,
                color,
                foreground,
                0.25,
                1);
        }
    }
}
