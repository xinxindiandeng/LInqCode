using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartGeometry
{
    // ------------------------------------------------------------------ 饼图

    private static ChartLayout ComputePie(
        ChartSpec spec, ChartRect canvas, ChartRect plot, ChartViewState state)
    {
        // 饼图只看占比：多系列时取第一个非空系列，与参考实现的「一个饼一个序列」一致。
        var series = spec.Series[0];
        var hidden = state.HiddenSeries;
        var total = 0d;
        for (var i = 0; i < series.Points.Count; i++)
        {
            if (!hidden.Contains(i))
            {
                total += Math.Abs(series.Points[i].Value);
            }
        }

        var slices = new List<ChartSlice>(series.Points.Count);
        if (total <= 0)
        {
            return new ChartLayout(canvas, plot, [], [], [], [], [], [], [], 0, 1, ChartKind.Pie);
        }

        // 隐藏一项后剩下扇形要重新铺满 360 度、占比也按「可见总量」重算 ——
        // 只跳过不重算的话，饼会缺一块，读者会以为数据丢了。
        var start = 0d;
        for (var i = 0; i < series.Points.Count; i++)
        {
            if (hidden.Contains(i))
            {
                continue;
            }

            var point = series.Points[i];
            var value = Math.Abs(point.Value);
            var sweep = value / total * 360;
            slices.Add(new ChartSlice(i, point.Label, point.Value, start, sweep)
            {
                Percent = value / total * 100,
            });
            start += sweep;
        }

        return new ChartLayout(canvas, plot, [], [], [], [], slices, [], [], 0, total, ChartKind.Pie);
    }

    /// <summary>饼图圆心与半径（绘制端与命中测试共用同一份算法）。</summary>
    public static (double CenterX, double CenterY, double Radius) PieCircle(ChartLayout layout)
    {
        var radius = Math.Min(layout.Plot.Width, layout.Plot.Height) * PieRadiusRatio;
        return (layout.Plot.CenterX, layout.Plot.CenterY, Math.Max(radius, 12));
    }
}
