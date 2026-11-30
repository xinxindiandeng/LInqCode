using System.Globalization;
using System.Net;
using System.Text;

namespace LinqCode.Core.Charts;

internal sealed partial class SvgChartCanvas : IChartCanvas
{
    // 路径：折线/多边形/面积与它们的 path 数据拼装。PathData 与 CloseShape 必须同片——闭合与描边共用一套坐标。
    public void StrokePolyline(
        IReadOnlyList<ChartPointPlot> points,
        string color,
        double strokeWidth,
        double opacity = 1,
        bool close = false,
        bool roundJoin = false)
    {
        if (points.Count == 0)
        {
            return;
        }

        _builder.Append("<path d=\"").Append(PathData(points, close)).Append("\" fill=\"none\" stroke=\"")
            .Append(ChartSvg.Esc(color)).Append('"');
        AppendOpacity("stroke-opacity", opacity);
        _builder.Append(" stroke-width=\"").Append(ChartSvg.N(strokeWidth)).Append('"');
        if (roundJoin)
        {
            _builder.Append(" stroke-linejoin=\"round\" stroke-linecap=\"round\"");
        }

        _builder.Append("/>");
    }

    public void FillPolygon(
        IReadOnlyList<ChartPointPlot> points,
        string fill,
        double fillOpacity = 1,
        string? stroke = null,
        double strokeWidth = 0,
        string? tooltip = null,
        bool roundJoin = false)
    {
        if (points.Count == 0)
        {
            return;
        }

        _builder.Append("<path d=\"").Append(PathData(points, true)).Append("\" fill=\"")
            .Append(ChartSvg.Esc(fill)).Append('"');
        AppendOpacity("fill-opacity", fillOpacity);
        if (!string.IsNullOrEmpty(stroke))
        {
            _builder.Append(" stroke=\"").Append(ChartSvg.Esc(stroke)).Append("\" stroke-width=\"")
                .Append(ChartSvg.N(strokeWidth)).Append('"');
        }

        if (roundJoin)
        {
            // 雷达多边形要和折线一样圆角收边，否则同一系列在两种图里看起来是两种线条。
            _builder.Append(" stroke-linejoin=\"round\"");
        }

        CloseShape("path", tooltip);
    }

    public void FillArea(IReadOnlyList<ChartPointPlot> points, double baselineY, string fill, double opacity)
    {
        if (points.Count == 0)
        {
            return;
        }

        var path = new StringBuilder(PathData(points, false));
        path.Append(" L").Append(ChartSvg.N(points[^1].X)).Append(' ').Append(ChartSvg.N(baselineY))
            .Append(" L").Append(ChartSvg.N(points[0].X)).Append(' ').Append(ChartSvg.N(baselineY)).Append(" Z");
        _builder.Append("<path d=\"").Append(path).Append("\" fill=\"").Append(ChartSvg.Esc(fill)).Append('"');
        AppendOpacity("fill-opacity", opacity);
        _builder.Append(" stroke=\"none\"/>");
    }

    /// <summary>折线路径：<c>M x y L x y …</c>，<paramref name="close"/> 时补 <c>Z</c>。</summary>
    private static string PathData(IReadOnlyList<ChartPointPlot> points, bool close)
    {
        var builder = new StringBuilder(points.Count * 16);
        for (var i = 0; i < points.Count; i++)
        {
            builder.Append(i == 0 ? 'M' : 'L').Append(ChartSvg.N(points[i].X)).Append(' ')
                .Append(ChartSvg.N(points[i].Y)).Append(' ');
        }

        if (close)
        {
            builder.Append('Z');
        }

        return builder.ToString();
    }

    /// <summary>收尾当前图元：无提示时自闭合，有提示时把 <c>&lt;title&gt;</c> 作为子元素塞进去。</summary>
    /// <remarks>
    /// 提示必须是<b>子元素</b>而不是同级兄弟：SVG 的悬浮提示只认「最近的可命中图元的 title」，
    /// 写成兄弟节点浏览器就不会在鼠标划到那一块时弹出来。
    /// </remarks>
    private void CloseShape(string element, string? tooltip)
    {
        if (string.IsNullOrEmpty(tooltip))
        {
            _builder.Append("/>");
            return;
        }

        _builder.Append("><title>").Append(ChartSvg.Esc(tooltip)).Append("</title></").Append(element).Append('>');
    }
}
