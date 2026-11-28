using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartGeometry
{
    // ------------------------------------------------------------------ 命中测试

    /// <summary>
    /// 找到离 (<paramref name="x"/>, <paramref name="y"/>) 最近的数据点，超出 <paramref name="tolerance"/>
    /// 像素就返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 放在内核而不是各前端各写一遍：判定半径、并列时取哪一个，直接决定「鼠标在两点中间时提示跳不跳」。
    /// 两端各写一份的话，同一次悬浮在 WPF 与 Avalonia 里会给出不同系列的值。
    /// </remarks>
    public static ChartMarker? HitTest(ChartLayout? layout, double x, double y, double tolerance = 12)
    {
        if (layout is null || layout.Markers.Count == 0)
        {
            return null;
        }

        ChartMarker? best = null;
        var bestDistance = double.MaxValue;
        var limit = Math.Max(tolerance, 0) * Math.Max(tolerance, 0);
        foreach (var marker in layout.Markers)
        {
            var dx = marker.X - x;
            var dy = marker.Y - y;
            var distance = (dx * dx) + (dy * dy);
            if (distance > limit || distance >= bestDistance)
            {
                // 并列时保留先出现的那一个：系列顺序稳定，提示就不会在两点之间来回跳。
                continue;
            }

            best = marker;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>
    /// 找到 (<paramref name="x"/>, <paramref name="y"/>) 落在的扇形；圆外或非饼图返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 饼图没有「数据点」——一个分类就是一整块扇面，所以命中判定必须按<b>角度</b>算，
    /// 只对圆心做 <see cref="HitTest"/> 的话用户点在扇面中间毫无反应。
    /// <para>
    /// 角度约定与 <see cref="ChartSlice.StartAngle"/> 一致：0 度在 12 点方向、顺时针为正。
    /// 屏幕坐标 y 向下，所以 <c>atan2(dx, -dy)</c> 正好给出「从 12 点顺时针」的角度。
    /// </para>
    /// </remarks>
    public static ChartSlice? HitSlice(ChartLayout? layout, double x, double y)
    {
        if (layout is null || layout.Kind != ChartKind.Pie || layout.Slices.Count == 0)
        {
            return null;
        }

        var (centerX, centerY, radius) = PieCircle(layout);
        var dx = x - centerX;
        var dy = y - centerY;
        if ((dx * dx) + (dy * dy) > radius * radius)
        {
            return null;
        }

        var degrees = Math.Atan2(dx, -dy) * 180 / Math.PI;
        if (degrees < 0)
        {
            degrees += 360;
        }

        // 取「起点不超过该角度」的最后一段：浮点误差让角度落到 360 出头时也不会漏掉末段。
        ChartSlice? found = null;
        foreach (var slice in layout.Slices)
        {
            if (degrees >= slice.StartAngle)
            {
                found = slice;
                if (degrees < slice.StartAngle + slice.SweepAngle)
                {
                    break;
                }
            }
        }

        return found;
    }
}
