using LinqCode.Core.Results;
using LINQPad.Controls;

namespace LINQPad;

public static partial class Util
{
    // 样式族：把值包成带样式的片段，返回值可以接着 .Dump()，也可以当最后一行自动输出。
    /// <summary>黄色高亮（参考实现的 <c>Util.Highlight</c>）。</summary>
    /// <param name="value">要高亮的值；走与 <c>.Dump()</c> 相同的格式化。</param>
    /// <example>
    /// <code>
    /// var total = 128;
    /// Util.Highlight(total).Dump("合计");
    /// </code>
    /// </example>
    public static ScriptContent Highlight(object? value) => Highlight(value, noGap: false);

    /// <inheritdoc cref="Highlight(object?)"/>
    /// <param name="noGap">true 时去掉内边距，用于「贴着前一段文字」的标注。</param>
    public static ScriptContent Highlight(object? value, bool noGap) =>
        ScriptContent.Span(noGap ? HighlightStyleNoGap : HighlightStyle, value);

    /// <summary>条件高亮：<paramref name="condition"/> 为 false 时原样返回，不改样式。</summary>
    public static ScriptContent HighlightIf(bool condition, object? value) =>
        condition ? Highlight(value, noGap: false) : ScriptContent.Span(string.Empty, value);

    /// <inheritdoc cref="HighlightIf(bool, object?)"/>
    public static ScriptContent HighlightIf(bool condition, object? value, bool noGap) =>
        condition ? Highlight(value, noGap) : ScriptContent.Span(string.Empty, value);

    /// <summary>套一段内联 CSS（参考实现的 <c>Util.WithStyle</c>）。</summary>
    /// <param name="value">要包裹的值。</param>
    /// <param name="css">CSS 声明文本，例如 <c>"color:red;font-weight:bold"</c>。</param>
    public static ScriptContent WithStyle(object? value, string css) =>
        ScriptContent.Span(css ?? string.Empty, value);

    /// <summary>套一个 CSS 类名（参考实现的 <c>Util.WithCssClass</c>）。</summary>
    /// <remarks>类名依赖样式表；结果区自己只有内置那几个类，自定义类要靠 <c>Util.RawHtml</c> 带样式表。</remarks>
    public static ScriptContent WithCssClass(object? value, string cssClass) =>
        ScriptContent.Span(string.Empty, value, cssClass);

    /// <summary>加一个标题再输出内容（参考实现的 <c>Util.WithHeading</c>）。</summary>
    /// <remarks>与 <c>.Dump("标题")</c> 的区别：这个标题是内容的一部分，跟着片段走，不占结果块标题位。</remarks>
    public static ScriptContent WithHeading(object? value, string heading)
    {
        var html = "<div class=\"lp-heading-group\"><div class=\"lp-heading\">"
            + System.Net.WebUtility.HtmlEncode(heading ?? string.Empty)
            + "</div><div class=\"lp-heading-body\">"
            + ScriptContent.FormatHtml(value)
            + "</div></div>";
        var plain = (heading ?? string.Empty) + Environment.NewLine + ScriptContent.FormatText(value);
        return ScriptContent.Block("lp-heading-wrap", html, plain);
    }

    /// <summary>灰色小字说明（参考实现的 <c>Util.Metatext</c>）。</summary>
    public static ScriptContent Metatext(string text) =>
        ScriptContent.Block("lp-metatext", System.Net.WebUtility.HtmlEncode(text ?? string.Empty), text ?? string.Empty);

    /// <summary>把一段 Markdown 渲染成结果区内容（参考实现的 <c>Util.Markdown</c>）。</summary>
    /// <remarks>
    /// 返回的是 <see cref="MarkdownViewer"/> 而不是一段裸 HTML —— 参考实现的返回类型就是控件，
    /// 所以 <c>panel.Children.Add(Util.Markdown(…))</c> 这种写法能直接成立；
    /// 若返回自造的片段类型，这行就编不过。
    /// <para>
    /// 支持标题、段落、列表、引用、围栏代码块与常用行内语法；表格与脚注不支持，
    /// 遇到时按普通段落输出原文而不是静默丢弃。
    /// </para>
    /// </remarks>
    public static MarkdownViewer Markdown(string markdown) => new(markdown ?? string.Empty);

    // 黄底黑字而不是「跟随主题」：高亮的意义就是在前景色里跳出来，
    // 深色主题下若改成暗黄底，跳出来的效果会打折。
    private const string HighlightStyle = "background:#ffe066;color:#1f1f1f;padding:0 3px;border-radius:2px";
    private const string HighlightStyleNoGap = "background:#ffe066;color:#1f1f1f";
}
