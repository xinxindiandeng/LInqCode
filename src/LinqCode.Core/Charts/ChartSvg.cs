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
internal sealed partial class SvgChartCanvas : IChartCanvas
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
}
