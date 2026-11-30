using System.Globalization;
using System.Net;
using System.Text;

namespace LinqCode.Core.Charts;

internal sealed partial class SvgChartCanvas : IChartCanvas
{
    // 扇形：圆心角度 → 起止点 → arc 指令。角度换算与扇形必须同片。
    public void FillPie(
        double centerX,
        double centerY,
        double radius,
        double startAngle,
        double sweepAngle,
        string fill,
        string stroke,
        double strokeOpacity,
        double strokeWidth)
    {
        var start = PointOnCircle(centerX, centerY, radius, startAngle);
        var end = PointOnCircle(centerX, centerY, radius, startAngle + sweepAngle);
        var large = sweepAngle > 180 ? 1 : 0;

        _builder.Append("<path d=\"M").Append(ChartSvg.N(centerX)).Append(' ').Append(ChartSvg.N(centerY))
            .Append(" L").Append(ChartSvg.N(start.X)).Append(' ').Append(ChartSvg.N(start.Y))
            .Append(" A").Append(ChartSvg.N(radius)).Append(' ').Append(ChartSvg.N(radius)).Append(" 0 ")
            .Append(large).Append(" 1 ").Append(ChartSvg.N(end.X)).Append(' ').Append(ChartSvg.N(end.Y))
            .Append(" Z\" fill=\"").Append(ChartSvg.Esc(fill)).Append("\" stroke=\"")
            .Append(ChartSvg.Esc(stroke)).Append('"');
        AppendOpacity("stroke-opacity", strokeOpacity);
        _builder.Append(" stroke-width=\"").Append(ChartSvg.N(strokeWidth)).Append("\"/>");
    }

    // ------------------------------------------------------------------ 内部

    /// <summary>0 度在 12 点方向、顺时针为正 → 与数学坐标（0 度在 3 点、逆时针）差 90 度并反号。</summary>
    private static (double X, double Y) PointOnCircle(double cx, double cy, double radius, double degrees)
    {
        var radians = (degrees - 90) * Math.PI / 180;
        return (cx + (radius * Math.Cos(radians)), cy + (radius * Math.Sin(radians)));
    }
}
