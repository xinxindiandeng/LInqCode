using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartPainter
{
    // 雷达图：极坐标轴 + 多边形序列。
    // ------------------------------------------------------------------ 雷达图

    /// <summary>
    /// 雷达图：刻度环 + 轴 + 每个系列一条闭合折线。
    /// </summary>
    /// <remarks>
    /// 环用折线而不是圆：环的边数跟着轴数走，画成正圆会让读者以为轴之间是连续量。
    /// 轴数不足时只印一句提示，不画任何残图。
    /// </remarks>
    private static void PaintRadar(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string foreground,
        string background,
        string? hint)
    {
        if (layout.RadarAxes.Count < 3)
        {
            canvas.DrawText(
                hint ?? ChartSvg.RadarHint,
                layout.Canvas.Width / 2,
                layout.Canvas.Height / 2,
                12,
                foreground,
                0.65,
                ChartTextAnchor.Middle);
            return;
        }

        var cx = layout.Plot.CenterX;
        var cy = layout.Plot.CenterY;

        foreach (var ring in layout.RadarRings)
        {
            canvas.StrokePolyline(ring.Points, foreground, 1, 0.16, true);
        }

        foreach (var axis in layout.RadarAxes)
        {
            canvas.DrawLine(cx, cy, axis.TipX, axis.TipY, foreground, 0.16, 1);
        }

        foreach (var axis in layout.RadarAxes)
        {
            // 锚点由内核按角度给出：左右两侧分别向两侧排，正上/正下居中。
            canvas.DrawText(
                ChartSvg.Truncate(axis.Label, ChartSvg.MaxRadarLabelChars),
                axis.LabelX,
                axis.LabelY + 3.5,
                AxisFontSize,
                foreground,
                0.8,
                ParseAnchor(axis.Anchor));
        }

        foreach (var shape in layout.RadarShapes)
        {
            if (shape.Points.Count < 3)
            {
                continue;
            }

            var color = ChartPalette.Pick(palette, shape.SeriesIndex);
            canvas.FillPolygon(shape.Points, color, 0.14, color, 2, null, true);
        }

        // 顶点也画出来并带提示：雷达图的「读一个值」就是读某个轴上的顶点。
        foreach (var marker in layout.Markers)
        {
            canvas.DrawCircle(
                marker.X,
                marker.Y,
                2.6,
                background,
                ChartPalette.Pick(palette, marker.SeriesIndex),
                1.6,
                MarkerTooltip(marker));
        }

        // 环的值贴着第一根轴（正上方那根）右侧写：与 ECharts 同位置。
        // 放在最后画、并且垫一块底色 —— 先画的话，数据多边形会从数字上面穿过去。
        foreach (var ring in layout.RadarRings)
        {
            var width = (ring.Label.Length * 5.8) + 6;
            const double height = 12;
            var x = cx + 3;
            var centerY = cy - ring.Radius;
            canvas.FillRect(x, centerY - (height / 2), width, height, background, 1, 2);
            canvas.DrawText(ring.Label, x + 3, centerY + 3, 9.5, foreground, 0.6);
        }
    }
}
