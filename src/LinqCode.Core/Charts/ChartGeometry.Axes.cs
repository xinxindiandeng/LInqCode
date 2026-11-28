using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartGeometry
{
    /// <summary>
    /// 纵轴范围：全非负时下限压到 0（柱状图必须从 0 起，否则长短会骗人），
    /// 有负数时下限向外取整，上限一律向上留到整刻度。
    /// </summary>
    /// <remarks>
    /// 按轴分开取值：双轴图里两条轴各自覆盖自己的数据，把另一条轴的量级混进来（比如毛利率 0.3
    /// 混进收入 12000）会让次轴折线压成贴着底边的一条直线。
    /// </remarks>
    private static (double Min, double Max) Range(
        ChartSpec spec, int axis, IReadOnlySet<int>? hidden = null)
    {
        var min = double.MaxValue;
        var max = double.MinValue;
        for (var index = 0; index < spec.Series.Count; index++)
        {
            var series = spec.Series[index];
            if (series.Axis != axis || hidden?.Contains(index) == true)
            {
                continue;
            }

            foreach (var point in series.Points)
            {
                min = Math.Min(min, point.Value);
                max = Math.Max(max, point.Value);
            }
        }

        if (min > max)
        {
            return (0, 1);
        }

        if (min >= 0)
        {
            min = 0;
        }

        if (max == min)
        {
            max = min + 1;
        }

        var step = NiceStep((max - min) / TickTarget);
        max = Math.Ceiling(max / step) * step;
        min = Math.Floor(min / step) * step;

        // 浮点乘法会把 3 算成 3.0000000000000004，刻度标签就会变成一长串。
        return (Round(min, step), Round(max, step));
    }

    private static List<ChartTick> BuildTicks(double min, double max, ChartRect plot)
    {
        var step = NiceStep((max - min) / TickTarget);
        var ticks = new List<ChartTick>();
        // 上限 40 个刻度：数据里出现极端值时（如 1e12 与 1 混着）不至于画成几千条网格线。
        for (var value = min; value <= max + (step / 1000) && ticks.Count < 40; value += step)
        {
            ticks.Add(new ChartTick(value, FormatValue(value, step), ValueToY(value, min, max, plot)));
        }

        return ticks;
    }

    private static double ValueToY(double value, double min, double max, ChartRect plot)
    {
        var span = max - min;
        var ratio = span <= 0 ? 0 : (value - min) / span;
        return plot.Bottom - (ratio * plot.Height);
    }

    /// <summary>与 <see cref="ValueToY"/> 相同，但结果夹进绘图区（放大后超范围的点/柱用）。</summary>
    private static double ValueToYClamped(double value, double min, double max, ChartRect plot) =>
        Math.Clamp(ValueToY(value, min, max, plot), plot.Y, plot.Bottom);

    /// <summary>
    /// 按缩放状态收窄纵轴范围。<paramref name="zoom"/> 为 1 时原样返回。
    /// </summary>
    /// <remarks>
    /// 锚点决定视线停在哪里：<c>0</c> 表示绘图区底边的值不动、向上裁，<c>1</c> 表示顶边的值不动。
    /// 这与「滚轮指着哪里就放大哪里」是同一件事 —— 鼠标在靠近某条线时，那条线不该跑出画面。
    /// </remarks>
    private static (double Min, double Max) ApplyZoom((double Min, double Max) range, ChartViewState state)
    {
        var (min, max) = range;
        var span = max - min;
        if (state.Zoom <= 1.0001 || span <= 0 || !double.IsFinite(span))
        {
            return range;
        }

        var zoomed = span / state.Zoom;
        var pivot = min + (span * state.Anchor);
        var low = pivot - (zoomed * state.Anchor);
        return (low, low + zoomed);
    }

    /// <summary>1 / 2 / 2.5 / 5 / 10 × 10^n 里取不小于目标值的最小一档。</summary>
    /// <remarks>公开是为了让刻度口径可单测：这条规则一改，所有图的纵轴都会变，必须钉住。</remarks>
    public static double NiceStep(double raw)
    {
        if (!double.IsFinite(raw) || raw <= 0)
        {
            return 1;
        }

        var exponent = Math.Floor(Math.Log10(raw));
        var power = Math.Pow(10, exponent);
        var fraction = raw / power;

        var pick = fraction switch
        {
            <= 1 => 1d,
            <= 2 => 2d,
            <= 2.5 => 2.5d,
            <= 5 => 5d,
            _ => 10d,
        };

        return pick * power;
    }

    /// <summary>按刻度步长决定小数位：步长 0.25 要两位，步长 100 不要小数。</summary>
    private static string FormatValue(double value, double step)
    {
        var decimals = step >= 1
            ? 0
            : Math.Min(4, (int)Math.Ceiling(-Math.Log10(step)));
        var text = value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    private static double Round(double value, double step)
    {
        var decimals = step >= 1 ? 0 : Math.Min(4, (int)Math.Ceiling(-Math.Log10(step)));
        return Math.Round(value, decimals);
    }
}
