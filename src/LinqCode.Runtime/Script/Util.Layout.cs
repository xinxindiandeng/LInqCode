using System.Collections;
using System.Text;

namespace LINQPad;

public static partial class Util
{
    // 排版小件：把几个值并成一行 / 用等宽字体显示 / 合成为一个片段。
    // 与 RawHtml / HorizontalRun 的区别：这几个返回内容对象而不是直接写结果区，
    // 所以既能当最后一行表达式自动输出，也能塞进 controls 的 Children 里。
    /// <summary>把若干值排成一行（单词流），<paramref name="withGaps"/> 决定字与字之间是否留空。</summary>
    /// <remarks>
    /// 与 <c>HorizontalRun</c> 的区别只有「元素之间是空格还是分栏」：
    /// 这里适合「几个短值要读成一句」，分栏那种适合「几个对象要各自带边框」。
    /// </remarks>
    public static ScriptContent WordRun(bool withGaps, params object?[] elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        return BuildWordRun(withGaps, elements);
    }

    /// <summary>把若干值排成一行（非泛型序列形态，方便直接喂 <see cref="ArrayList"/> 之类）。</summary>
    public static ScriptContent WordRun(bool withGaps, IEnumerable elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        return BuildWordRun(withGaps, elements.Cast<object?>().ToArray());
    }

    /// <summary>用等宽字体显示一个值（参考实现的 <c>Util.FixedFont</c>）。</summary>
    /// <param name="data">要显示的值，走与 Dump 相同的格式化。</param>
    /// <param name="color">文字颜色，CSS 颜色值；<see langword="null"/> 表示跟随主题。</param>
    /// <param name="fontSize">字号，CSS 长度值（如 <c>"12px"</c>）；<see langword="null"/> 表示跟随正文。</param>
    public static ScriptContent FixedFont(object? data, string? color = null, string? fontSize = null)
    {
        // 内联样式而不是类名：导出 HTML 时结果区没有自己的样式表，靠类名会全部失效。
        var style = new StringBuilder("font-family:Consolas,'Courier New',monospace");
        if (!string.IsNullOrWhiteSpace(color))
        {
            style.Append(";color:").Append(color);
        }

        if (!string.IsNullOrWhiteSpace(fontSize))
        {
            style.Append(";font-size:").Append(fontSize);
        }

        return ScriptContent.Span(style.ToString(), data, "lp-fixedfont");
    }

    /// <summary>把若干值合成一个片段（元素之间不加任何分隔）。</summary>
    /// <remarks>
    /// 参考实现用它把「拼好的一半 HTML」和「一个值」接成同一块内容。
    /// 这里同样只做拼接，不改变每个元素自己的渲染方式。
    /// </remarks>
    public static ScriptContent Merge(params object?[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var html = new StringBuilder("<span class=\"lp-merge\">");
        var plain = new StringBuilder();
        foreach (var element in content)
        {
            html.Append(ScriptContent.FormatHtml(element));
            plain.Append(ScriptContent.FormatText(element));
        }

        html.Append("</span>");
        return new ScriptContent(html.ToString(), plain.ToString());
    }

    /// <summary>WordRun 的公共实现。</summary>
    private static ScriptContent BuildWordRun(bool withGaps, object?[] elements)
    {
        var html = new StringBuilder("<span class=\"lp-wordrun\">");
        var plain = new StringBuilder();
        for (var index = 0; index < elements.Length; index++)
        {
            if (index > 0 && withGaps)
            {
                // 用不换行空格而不是普通空格：块级显示时会连续空白折叠，空隙就没了。
                html.Append("<span class=\"lp-gap\">&nbsp;</span>");
                plain.Append(' ');
            }

            html.Append(ScriptContent.FormatHtml(elements[index]));
            plain.Append(ScriptContent.FormatText(elements[index]));
        }

        html.Append("</span>");
        return new ScriptContent(html.ToString(), plain.ToString());
    }
}
