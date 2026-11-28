using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartGeometry
{
    // ------------------------------------------------------------------ 雷达图

    /// <summary>
    /// 雷达图：等角分布若干轴，每个系列按轴取值连成闭合多边形。
    /// </summary>
    /// <remarks>
    /// 两条规则写死在这里而不是交给绘制端：
    /// <list type="number">
    /// <item>轴数少于 3 返回空布局 —— 两条轴围不出多边形，画出来实际是一条折返的线，
    /// 会被读成「趋势图」；空布局 + 两端同一句提示比画错的图诚实。</item>
    /// <item>负值按 0 处理 —— 半径不能是负数，取绝对值又会把「亏损」画成「盈利」。</item>
    /// </list>
    /// </remarks>
    private static ChartLayout ComputeRadar(
        ChartSpec spec, ChartRect canvas, ChartRect plot, ChartViewState state)
    {
        var categories = spec.Categories;
        var hidden = state.HiddenSeries;
        var markers = new List<ChartMarker>(spec.Series.Count * categories.Count);

        // 上限只按可见系列取：藏掉「几乎顶满外环」的那条之后，剩下几条才看得出层次。
        var max = 0d;
        for (var index = 0; index < spec.Series.Count; index++)
        {
            if (hidden.Contains(index))
            {
                continue;
            }

            foreach (var point in spec.Series[index].Points)
            {
                max = Math.Max(max, point.Value);
            }
        }

        if (categories.Count < 3 || max <= 0)
        {
            return new ChartLayout(canvas, plot, [], [], [], [], [], [], [], 0, Math.Max(max, 0), ChartKind.Radar);
        }

        // 上限取整到刻度步长的整数倍：环标签才会是 20 / 40 / 60 / 80，而不是 23.7 / 47.4 / …
        var step = NiceStep(max / RadarRingCount);
        max = Round(step * RadarRingCount, step);

        // 半径要把轴标签一起算进去：标签挂在尖端外侧 16px，半径按「可用区域 × 比例」算会顶出绘图区。
        var radius = Math.Max((Math.Min(plot.Width, plot.Height) / 2) - RadarLabelGap - 4, 24);
        var (cx, cy) = (plot.CenterX, plot.CenterY);
        var count = categories.Count;

        var axes = new List<ChartRadarAxis>(count);
        for (var i = 0; i < count; i++)
        {
            var angle = 360.0 * i / count;
            var tip = PointOnRadar(cx, cy, radius, angle);
            var anchorPoint = PointOnRadar(cx, cy, radius + RadarLabelGap, angle);
            // 正上方/正下方的余弦接近 0，仍用「左对齐/右对齐」会把标签顶偏半个字宽。
            var anchor = Math.Abs(anchorPoint.X - cx) < radius * 0.12
                ? "middle"
                : anchorPoint.X > cx ? "start" : "end";
            axes.Add(new ChartRadarAxis(
                categories[i], angle, tip.X, tip.Y, anchorPoint.X, anchorPoint.Y, anchor));
        }

        var rings = new List<ChartRadarRing>(RadarRingCount);
        for (var i = 1; i <= RadarRingCount; i++)
        {
            var value = step * i;
            var ringRadius = radius * i / RadarRingCount;
            var ringPoints = new List<ChartPointPlot>(count);
            foreach (var axis in axes)
            {
                var vertex = PointOnRadar(cx, cy, ringRadius, axis.Angle);
                ringPoints.Add(new ChartPointPlot(vertex.X, vertex.Y));
            }

            rings.Add(new ChartRadarRing(value, FormatValue(value, step), ringRadius, ringPoints));
        }

        var shapes = new List<ChartRadarShape>(spec.Series.Count);
        for (var s = 0; s < spec.Series.Count; s++)
        {
            if (hidden.Contains(s))
            {
                continue;
            }

            var series = spec.Series[s];
            // 按轴名取值而不是按点序：多系列里各系列可能只覆盖部分轴，按序对齐会整体错开一个轴。
            var byLabel = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var point in series.Points)
            {
                byLabel[point.Label] = Math.Max(point.Value, 0);
            }

            var points = new List<ChartPointPlot>(count);
            foreach (var axis in axes)
            {
                byLabel.TryGetValue(axis.Label, out var value);
                var vertex = PointOnRadar(cx, cy, radius * (value / max), axis.Angle);
                points.Add(new ChartPointPlot(vertex.X, vertex.Y));
                markers.Add(new ChartMarker(s, series.Name, axis.Label, value, vertex.X, vertex.Y));
            }

            shapes.Add(new ChartRadarShape(s, series.Name, points));
        }

        return new ChartLayout(canvas, plot, [], [], [], [], [], [], markers, 0, max, ChartKind.Radar)
        {
            RadarAxes = axes,
            RadarRings = rings,
            RadarShapes = shapes,
        };
    }

    /// <summary>雷达图的极坐标：0 度在正上方、顺时针为正（与饼图同口径），故 <c>x = cx + r·sinθ</c>。</summary>
    private static (double X, double Y) PointOnRadar(double cx, double cy, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return (cx + (radius * Math.Sin(radians)), cy - (radius * Math.Cos(radians)));
    }
}
