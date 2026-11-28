using System.Globalization;
using System.Net;
using System.Text;

namespace LinqCode.Core.Charts;

/// <summary>图表配色。两个前端取同一份，明暗主题各一套。</summary>
/// <remarks>
/// 色值以十六进制字符串给出：SVG 端要拼进 <c>fill</c>，Avalonia 端要 <c>Color.Parse</c>，
/// 两边都能吃字符串，所以这里是唯一不需要转换的中立形态。
/// </remarks>
public static class ChartPalette
{
    /// <summary>浅色主题：蓝 / 橙 / 绿 / 紫 / 青 / 红 / 黄 / 灰，与语法高亮同族但不撞色。</summary>
    public static IReadOnlyList<string> Light { get; } =
        ["#2F6FEB", "#E8850B", "#1B8F5A", "#8250DF", "#0E8CA8", "#D1453B", "#B58900", "#6E7781"];

    /// <summary>深色主题：同色相提亮一档，保证深底上够亮。</summary>
    public static IReadOnlyList<string> Dark { get; } =
        ["#4E9CFF", "#F5A742", "#38C98A", "#A78BFA", "#35B6D6", "#F47067", "#D6A93A", "#9AA4AF"];

    public static IReadOnlyList<string> For(bool dark) => dark ? Dark : Light;

    /// <summary>按系列下标取色；系列多于配色时循环。</summary>
    public static string Pick(IReadOnlyList<string> palette, int index) =>
        palette[((index % palette.Count) + palette.Count) % palette.Count];
}

/// <summary>
/// 把图表画成一段内联 SVG 字符串（结果页里直接插进 HTML 用）。
/// </summary>
/// <remarks>
/// 为什么是 SVG 而不是位图：WPF 的结果区是 WebView 里的 HTML 文档，
/// 内联一段 SVG 就能得到矢量、可缩放、可 Ctrl+滚轮放大的图，不用为图表专门开一个原生控件区。
/// 画法与导出 PNG 共用 <see cref="ChartPainter"/>，本类只是把它落到 SVG 标记上的那台设备 ——
/// 两端导出的 PNG 与这里看到的矢量图因此不会是「两张不同的图」。
/// </remarks>
public static class ChartSvg
{
    /// <summary>横轴标签最多显示的字数：再长就省略，避免相邻标签叠在一起。</summary>
    /// <remarks>公开是给 Avalonia 端自绘复用：两端截断比例不同，同一张图文字长度就不一样。</remarks>
    public const int MaxLabelChars = 14;

    /// <summary>雷达图轴标题最多显示的字数：轴标题围绕圆心排布，比横轴更容易撞到相邻的轴。</summary>
    public const int MaxRadarLabelChars = 8;

    /// <summary>
    /// 雷达图画不出多边形时的提示（轴数少于 3）。
    /// </summary>
    /// <remarks>公开成常量是为了让 Avalonia 端显示同一句：两端各写一句中文，改一处就漏一处。</remarks>
    public const string RadarHint = "雷达图至少需要 3 个分类";

    /// <summary>没有任何数据时的占位文字。</summary>
    /// <remarks>三个出口（SVG / 自绘控件 / PNG）共用：空图导出成一句提示，比导出一张空白纸有用。</remarks>
    public const string EmptyHint = "没有可绘制的数据";

    /// <summary>次轴系列在图例与悬浮提示里的后缀。</summary>
    /// <remarks>同样公开给 Avalonia 端：两端各写一次「（右轴）」，迟早有一端写成半角括号。</remarks>
    public const string SecondarySuffix = "（右轴）";

    /// <summary>
    /// 渲染。<paramref name="foreground"/> 是文字与网格线颜色，<paramref name="background"/> 是画布底色。
    /// </summary>
    /// <param name="state">交互状态（隐藏的系列、纵轴缩放）；<c>null</c> 表示原始视图。</param>
    public static string Render(
        ChartSpec? spec,
        double width,
        double height,
        IReadOnlyList<string> palette,
        string foreground,
        string background,
        ChartViewState? state = null)
    {
        var canvas = new SvgChartCanvas(width, height);
        ChartPainter.Paint(canvas, spec, palette, foreground, background, null, null, state);
        return canvas.ToMarkup();
    }

    // ------------------------------------------------------------------ 工具（设备侧共用）

    /// <summary>数值转文本：定点、最多两位小数、不带千分位（SVG 属性不接受逗号）。</summary>
    internal static string N(double value) =>
        double.IsFinite(value) ? value.ToString("0.##", CultureInfo.InvariantCulture) : "0";

    /// <summary>XML 转义。<c>&amp;</c> 必须先转，否则 <c>&lt;</c> 会变成 <c>&amp;lt;</c> 的二次转义。</summary>
    internal static string Esc(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    /// <summary>按显示宽度截断（CJK 按 2 个字符宽算），超长补省略号。</summary>
    /// <remarks>公开是给 Avalonia 端自绘复用：两端标签必须用同一套截断规则，否则同一张图文字不一样长。</remarks>
    public static string Truncate(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var budget = maxChars * 2;
        var used = 0;
        for (var i = 0; i < text.Length; i++)
        {
            used += IsWide(text[i]) ? 2 : 1;
            if (used > budget)
            {
                return text[..i] + "…";
            }
        }

        return text;
    }

    /// <summary>估算一行文字的像素宽度：CJK 按两个半角格算。</summary>
    /// <remarks>
    /// 图例换行判断用得上：按 <c>text.Length</c> 线性估算，中文名会被算窄一半，
    /// 「毛利率（右轴）」这种带后缀的条目就会挤出画布右边界。
    /// </remarks>
    internal static double EstimateWidth(string text)
    {
        var wide = 0;
        foreach (var c in text)
        {
            if (IsWide(c))
            {
                wide++;
            }
        }

        return ((text.Length - wide) * 6.3) + (wide * 12.0);
    }

    private static bool IsWide(char c) => c >= 0x2E80 && c <= 0xA4CF;
}

/// <summary>
/// 把 <see cref="IChartCanvas"/> 的每一次落笔写成 SVG 标记。
/// </summary>
/// <remarks>
/// 一台「只会往字符串里追加标签」的设备。工具提示写成图元的子元素 <c>&lt;title&gt;</c>：
/// 结果页是静态文档，浏览器原生提示不依赖脚本，复制/打印/另存都还带着。
/// </remarks>
internal sealed class SvgChartCanvas : IChartCanvas
{
    private readonly StringBuilder _builder;

    public SvgChartCanvas(double width, double height)
    {
        Width = width;
        Height = height;
        _builder = new StringBuilder(4096);
        _builder.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"lp-chart-svg\" role=\"img\" ")
            .Append("viewBox=\"0 0 ").Append(ChartSvg.N(width)).Append(' ').Append(ChartSvg.N(height))
            .Append("\" width=\"").Append(ChartSvg.N(width)).Append("\" height=\"").Append(ChartSvg.N(height))
            .Append("\" font-family=\"").Append(ChartSvg.Esc(ChartExport.FontStack)).Append("\">");
    }

    public double Width { get; }

    public double Height { get; }

    /// <summary>收尾并取出完整标记（含根元素闭合）。调用两次结果相同，不会重复追加。</summary>
    public string ToMarkup() => _builder.ToString() + "</svg>";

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

    public void DrawText(
        string text,
        double x,
        double y,
        double fontSize,
        string color,
        double opacity = 1,
        ChartTextAnchor anchor = ChartTextAnchor.Start,
        bool bold = false,
        double rotateDegrees = 0)
    {
        _builder.Append("<text x=\"").Append(ChartSvg.N(x)).Append("\" y=\"").Append(ChartSvg.N(y))
            .Append("\" text-anchor=\"").Append(AnchorName(anchor)).Append("\" font-size=\"")
            .Append(ChartSvg.N(fontSize)).Append('"');
        if (bold)
        {
            _builder.Append(" font-weight=\"600\"");
        }

        _builder.Append(" fill=\"").Append(ChartSvg.Esc(color)).Append('"');
        AppendOpacity("opacity", opacity);
        if (rotateDegrees != 0)
        {
            _builder.Append(" transform=\"rotate(").Append(ChartSvg.N(rotateDegrees)).Append(' ')
                .Append(ChartSvg.N(x)).Append(' ').Append(ChartSvg.N(y)).Append(")\"");
        }

        _builder.Append('>').Append(ChartSvg.Esc(text)).Append("</text>");
    }

    // ------------------------------------------------------------------ 内部

    /// <summary>0 度在 12 点方向、顺时针为正 → 与数学坐标（0 度在 3 点、逆时针）差 90 度并反号。</summary>
    private static (double X, double Y) PointOnCircle(double cx, double cy, double radius, double degrees)
    {
        var radians = (degrees - 90) * Math.PI / 180;
        return (cx + (radius * Math.Cos(radians)), cy + (radius * Math.Sin(radians)));
    }

    private static string AnchorName(ChartTextAnchor anchor) => anchor switch
    {
        ChartTextAnchor.Middle => "middle",
        ChartTextAnchor.End => "end",
        _ => "start",
    };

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

    /// <summary>透明度只在需要时写：属性越多、标记越长，WebView 里一次性插入大文档越慢。</summary>
    private void AppendOpacity(string name, double opacity)
    {
        if (opacity is > 0 and < 1)
        {
            _builder.Append(' ').Append(name).Append("=\"").Append(ChartSvg.N(opacity)).Append('"');
        }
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
