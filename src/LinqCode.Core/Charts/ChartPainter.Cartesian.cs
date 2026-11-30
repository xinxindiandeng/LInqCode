using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartPainter
{
    // 直角坐标系：网格、坐标轴、刻度、折线/柱/散点。改比例尺必须连着刻度一起看。
    // ------------------------------------------------------------------ 笛卡尔

    private static void PaintCartesian(
        IChartCanvas canvas,
        ChartLayout layout,
        ChartSpec spec,
        IReadOnlyList<string> palette,
        string foreground,
        string background)
    {
        var plot = layout.Plot;

        // 网格线 + 纵轴标签
        foreach (var tick in layout.YTicks)
        {
            canvas.DrawLine(plot.X, tick.Y, plot.Right, tick.Y, foreground, 0.14, 1);

            // 右对齐到绘图区左侧 8px：数字位数不同也不会左右晃。
            canvas.DrawText(tick.Label, plot.X - 8, tick.Y + 3.5, AxisFontSize, foreground, 0.75, ChartTextAnchor.End);
        }

        // 右轴刻度：只有双轴图才有。只画标签与一条淡轴线、不画网格线 ——
        // 两条轴共用同一段像素高度，两套网格交错会让人把网格当成数据。
        if (layout.HasSecondaryAxis)
        {
            canvas.DrawLine(plot.Right, plot.Y, plot.Right, plot.Bottom, foreground, 0.3, 1);
            foreach (var tick in layout.YTicksRight)
            {
                canvas.DrawText(
                    tick.Label,
                    plot.Right + 8,
                    tick.Y + 3.5,
                    AxisFontSize,
                    foreground,
                    0.75,
                    ChartTextAnchor.Start);
            }
        }

        // 零线画实一点：正负混合时没有零线几乎读不出方向。
        if (layout.MinValue < 0 && layout.MaxValue > 0)
        {
            var zeroY = plot.Bottom - (((0 - layout.MinValue) / (layout.MaxValue - layout.MinValue)) * plot.Height);
            canvas.DrawLine(plot.X, zeroY, plot.Right, zeroY, foreground, 0.45, 1);
        }

        // 横轴标签：按带宽估算能放几个字，太窄就只画省略号，绝不叠字。
        var bandWidth = layout.Bands.Count == 0 ? plot.Width : plot.Width / layout.Bands.Count;
        var maxChars = (int)Math.Floor(bandWidth / 7.0);
        foreach (var band in layout.Bands)
        {
            var label = maxChars <= 1 ? "…" : ChartSvg.Truncate(band.Label, Math.Min(maxChars, ChartSvg.MaxLabelChars));
            canvas.DrawText(label, band.Center, plot.Bottom + 14, AxisFontSize, foreground, 0.8, ChartTextAnchor.Middle);
        }

        // 柱状
        foreach (var bar in layout.Bars)
        {
            canvas.FillRect(
                bar.Rect.X,
                bar.Rect.Y,
                bar.Rect.Width,
                Math.Max(bar.Rect.Height, 0.5),
                ChartPalette.Pick(palette, bar.SeriesIndex),
                1,
                2,
                MarkerTooltip(bar.Marker));
        }

        // 面积：先铺填充再描线，线压在填充上才看得清。
        foreach (var area in layout.Areas)
        {
            if (area.Points.Count == 0)
            {
                continue;
            }

            canvas.FillArea(area.Points, area.BaselineY, ChartPalette.Pick(palette, area.SeriesIndex), 0.18);
        }

        // 折线/面积连线（散点没有线：布局里 Lines 就是空的）
        foreach (var line in layout.Lines)
        {
            if (line.Points.Count == 0)
            {
                continue;
            }

            canvas.StrokePolyline(line.Points, ChartPalette.Pick(palette, line.SeriesIndex), 2, 1, false, true);
        }

        // 点标记：折线/面积画空心圆，散点画实心圆（只看点位、没有连线可依）。
        // 每点带 tooltip，于是「悬浮看数值」在 WebView 里由浏览器原生提示承担，不需要注入脚本。
        if (layout.Kind != ChartKind.Bar)
        {
            var filled = layout.Kind == ChartKind.Scatter;
            foreach (var marker in layout.Markers)
            {
                var color = ChartPalette.Pick(palette, marker.SeriesIndex);
                canvas.DrawCircle(
                    marker.X,
                    marker.Y,
                    filled ? 3.6 : 2.6,
                    filled ? color : background,
                    color,
                    1.6,
                    MarkerTooltip(marker));
            }
        }

        // 轴名：横轴名居中贴底，纵轴名竖排贴左（旋转 -90 度后文字沿 y 轴向上）。
        if (!string.IsNullOrWhiteSpace(spec.XTitle))
        {
            canvas.DrawText(
                spec.XTitle!,
                plot.CenterX,
                layout.Canvas.Height - 2,
                AxisFontSize,
                foreground,
                MutedOpacity,
                ChartTextAnchor.Middle);
        }

        if (!string.IsNullOrWhiteSpace(spec.YTitle))
        {
            canvas.DrawText(
                spec.YTitle!,
                12,
                plot.CenterY,
                AxisFontSize,
                foreground,
                MutedOpacity,
                ChartTextAnchor.Middle,
                false,
                -90);
        }
    }
}
