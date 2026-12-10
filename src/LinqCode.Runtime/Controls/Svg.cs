using System.Globalization;
using System.Text;

namespace LINQPad.Controls;

/// <summary>内联 SVG（参考实现的 <c>Svg</c>）：把一段 SVG 标记原样嵌进结果区。</summary>
/// <remarks>
/// 【为什么还要解析 outerXml】<c>Svg(outerXml)</c> 收的是一整段 <c>&lt;svg …&gt;…&lt;/svg&gt;</c>，
/// 但脚本随后还会写 <c>svg.Width = 400</c>。如果整段原样输出，那些属性就全废了；
/// 所以构造时把 <c>width</c> / <c>height</c> / <c>viewBox</c> 和内层内容拆出来，
/// 渲染时再重新拼 —— 属性与内容始终以本对象的字段为准。
/// <para>
/// 解析失败（没有 <c>&lt;svg</c> 开标签）时退化成「整段当内容」：宁可尺寸属性失效，
/// 也不要把脚本给的图吞掉。
/// </para>
/// </remarks>
public class Svg : Control
{
    private int _width;
    private int _height;

    /// <summary>用内层标记与字符串尺寸构造。</summary>
    /// <param name="innerContent">SVG 的内层标记。</param>
    /// <param name="width">宽度（CSS 值）。</param>
    /// <param name="height">高度（CSS 值）。</param>
    /// <param name="viewBox">视窗（如 <c>0 0 100 100</c>）。</param>
    public Svg(string innerContent, string width, string height, string viewBox)
        : base("svg")
    {
        Content = innerContent;
        WidthString = width;
        HeightString = height;
        ViewBox = viewBox;
    }

    /// <summary>用内层标记与像素尺寸构造。</summary>
    public Svg(string innerContent, int width, int height, string viewBox)
        : base("svg")
    {
        Content = innerContent;
        Width = width;
        Height = height;
        ViewBox = viewBox;
    }

    /// <summary>用内层标记、像素尺寸与缩放系数构造。</summary>
    /// <param name="scaleFactor">按该系数放大/缩小（同时作用于宽度、高度与视窗）。</param>
    public Svg(string innerContent, int width, int height, double scaleFactor)
        : this(
            innerContent,
            (int)Math.Round(width * scaleFactor),
            (int)Math.Round(height * scaleFactor),
            string.Format(
                CultureInfo.InvariantCulture,
                "0 0 {0} {1}",
                width,
                height))
    {
    }

    /// <summary>用一整段 SVG 标记构造（<c>&lt;svg …&gt;…&lt;/svg&gt;</c>）。</summary>
    public Svg(string outerXml)
        : base("svg") => LoadOuterXml(outerXml ?? string.Empty);

    /// <summary>像素宽度；赋值会清掉 <see cref="WidthString"/>（两者是同一个位置）。</summary>
    public int Width
    {
        get => _width;
        set
        {
            _width = value;
            WidthString = string.Empty;
        }
    }

    /// <summary>像素高度；赋值会清掉 <see cref="HeightString"/>。</summary>
    public int Height
    {
        get => _height;
        set
        {
            _height = value;
            HeightString = string.Empty;
        }
    }

    /// <summary>字符串宽度（可带单位）；非空时优先于 <see cref="Width"/>。</summary>
    public string WidthString { get; set; } = string.Empty;

    /// <summary>字符串高度（可带单位）；非空时优先于 <see cref="Height"/>。</summary>
    public string HeightString { get; set; } = string.Empty;

    /// <summary>视窗（<c>viewBox</c>）。</summary>
    public string ViewBox { get; set; } = string.Empty;

    /// <summary>内层标记（原样输出）。</summary>
    public string Content { get; set; } = string.Empty;

    /// <inheritdoc />
    protected override void RenderAttributes(StringBuilder builder, HashSet<string> written)
    {
        var width = WidthString.Length > 0
            ? WidthString
            : _width > 0 ? _width.ToString(CultureInfo.InvariantCulture) : string.Empty;
        var height = HeightString.Length > 0
            ? HeightString
            : _height > 0 ? _height.ToString(CultureInfo.InvariantCulture) : string.Empty;

        if (width.Length > 0)
        {
            AppendIfNew(builder, written, "width", width);
        }

        if (height.Length > 0)
        {
            AppendIfNew(builder, written, "height", height);
        }

        if (ViewBox.Length > 0)
        {
            AppendIfNew(builder, written, "viewBox", ViewBox);
        }
    }

    /// <inheritdoc />
    protected override void RenderBody(StringBuilder builder) => builder.Append(Content);

    private void LoadOuterXml(string outerXml)
    {
        var open = outerXml.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        var tagEnd = open < 0 ? -1 : outerXml.IndexOf('>', open);
        if (open < 0 || tagEnd < 0)
        {
            // 不是完整的 <svg> 标记：当内层内容处理，尺寸属性保持默认。
            Content = outerXml;
            return;
        }

        var attributes = outerXml[(open + 4)..tagEnd];
        var close = outerXml.LastIndexOf("</svg", StringComparison.OrdinalIgnoreCase);
        Content = close > tagEnd ? outerXml[(tagEnd + 1)..close] : string.Empty;
        WidthString = ReadAttribute(attributes, "width") ?? string.Empty;
        HeightString = ReadAttribute(attributes, "height") ?? string.Empty;
        ViewBox = ReadAttribute(attributes, "viewBox") ?? string.Empty;
    }

    /// <summary>从开标签的属性串里读一个属性值；读不到返回 <see langword="null"/>。</summary>
    /// <remarks>
    /// 手写而不是用正则：`System.Text.RegularExpressions` 的静态 API 会触发 SYSLIB1045
    /// （要求改 GeneratedRegex），而为一次解析把类改成 <c>partial</c> 不划算。
    /// </remarks>
    private static string? ReadAttribute(string attributes, string name)
    {
        var index = 0;
        while (index < attributes.Length)
        {
            var hit = attributes.IndexOf(name, index, StringComparison.OrdinalIgnoreCase);
            if (hit < 0)
            {
                return null;
            }

            var before = hit == 0 || char.IsWhiteSpace(attributes[hit - 1]);
            var after = hit + name.Length;
            if (!before || after >= attributes.Length || attributes[after] != '=')
            {
                index = hit + name.Length;
                continue;
            }

            var cursor = after + 1;
            while (cursor < attributes.Length && char.IsWhiteSpace(attributes[cursor]))
            {
                cursor++;
            }

            if (cursor >= attributes.Length || (attributes[cursor] != '"' && attributes[cursor] != '\''))
            {
                return null;
            }

            var quote = attributes[cursor];
            var end = attributes.IndexOf(quote, cursor + 1);
            return end < 0 ? null : attributes[(cursor + 1)..end];
        }

        return null;
    }
}
