using System.Globalization;
using System.Net;
using System.Text;

namespace LinqCode.Core.Charts;

internal sealed partial class SvgChartCanvas : IChartCanvas
{
    // 基本图元：矩形、圆、线。所有图形的坐标与透明度都从这里出去。
    public void FillRect(
        double x,
        double y,
        double width,
        double height,
        string color,
        double opacity = 1,
        double cornerRadius = 0,
        string? tooltip = null)
    {
        _builder.Append("<rect x=\"").Append(ChartSvg.N(x)).Append("\" y=\"").Append(ChartSvg.N(y))
            .Append("\" width=\"").Append(ChartSvg.N(width)).Append("\" height=\"").Append(ChartSvg.N(height))
            .Append("\" fill=\"").Append(ChartSvg.Esc(color)).Append('"');
        AppendOpacity("fill-opacity", opacity);
        if (cornerRadius > 0)
        {
            _builder.Append(" rx=\"").Append(ChartSvg.N(cornerRadius)).Append('"');
        }

        CloseShape("rect", tooltip);
    }

    public void FillCircle(double centerX, double centerY, double radius, string color, double opacity = 1)
    {
        _builder.Append("<circle cx=\"").Append(ChartSvg.N(centerX)).Append("\" cy=\"").Append(ChartSvg.N(centerY))
            .Append("\" r=\"").Append(ChartSvg.N(radius)).Append("\" fill=\"").Append(ChartSvg.Esc(color))
            .Append('"');
        AppendOpacity("fill-opacity", opacity);
        _builder.Append("/>");
    }

    public void DrawCircle(
        double centerX,
        double centerY,
        double radius,
        string fill,
        string stroke,
        double strokeWidth,
        string? tooltip = null)
    {
        _builder.Append("<circle cx=\"").Append(ChartSvg.N(centerX)).Append("\" cy=\"").Append(ChartSvg.N(centerY))
            .Append("\" r=\"").Append(ChartSvg.N(radius)).Append("\" fill=\"").Append(ChartSvg.Esc(fill))
            .Append("\" stroke=\"").Append(ChartSvg.Esc(stroke)).Append("\" stroke-width=\"")
            .Append(ChartSvg.N(strokeWidth)).Append('"');
        CloseShape("circle", tooltip);
    }

    public void DrawLine(
        double x1,
        double y1,
        double x2,
        double y2,
        string color,
        double opacity = 1,
        double strokeWidth = 1)
    {
        _builder.Append("<line x1=\"").Append(ChartSvg.N(x1)).Append("\" y1=\"").Append(ChartSvg.N(y1))
            .Append("\" x2=\"").Append(ChartSvg.N(x2)).Append("\" y2=\"").Append(ChartSvg.N(y2))
            .Append("\" stroke=\"").Append(ChartSvg.Esc(color)).Append('"');
        AppendOpacity("stroke-opacity", opacity);
        _builder.Append(" stroke-width=\"").Append(ChartSvg.N(strokeWidth)).Append("\"/>");
    }
}
