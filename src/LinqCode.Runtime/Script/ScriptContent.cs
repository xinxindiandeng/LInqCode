using System.Net;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

/// <summary>
/// 脚本侧「自带样式的内容」：把值包成一个片段，Dump 时直出 HTML 而不是展开成对象图。
/// </summary>
/// <remarks>
/// 【为什么返回对象而不是 void】参考实现里 <c>Util.Highlight("x")</c> 的返回值可以接着
/// <c>.Dump()</c>，也常被当成最后一行表达式自动输出。若做成 <c>void</c>：
/// 前者编译不过（CS0023），后者又要先写结果再自动 Dump 一次 —— 两条路都不对。
/// 让它实现 <see cref="IHtmlContent"/>，就同时满足「可链式」与「只输出一次」。
/// <para>
/// 内容里的值走 <see cref="ResultsWriter.FormatValue"/>，与 <c>.Dump()</c> 出来的单元格
/// 长得一模一样（字符串带引号、数字有配色），不会出现「高亮之后数字变成黑字」。
/// </para>
/// </remarks>
public sealed class ScriptContent : IHtmlContent
{
    private readonly string _html;
    private readonly string _plain;

    internal ScriptContent(string html, string plain)
    {
        _html = html;
        _plain = plain;
    }

    public string ToHtml() => _html;

    public string ToPlainText() => _plain;

    public override string ToString() => _plain;

    /// <summary>把一个值格式化成结果区的 HTML；没有执行上下文时降级成转义文本。</summary>
    internal static string FormatHtml(object? value)
    {
        if (ResultsWriter.Current is { } writer)
        {
            return writer.FormatValue(value);
        }

        return value is null
            ? "<span class=\"lp-null\">null</span>"
            : WebUtility.HtmlEncode(value.ToString() ?? string.Empty);
    }

    /// <summary>把一个值降级成纯文本；HTML 片段（嵌套使用）取它自己的文本形态。</summary>
    internal static string FormatText(object? value) => value switch
    {
        null => "null",
        IHtmlContent content => content.ToPlainText(),
        _ => value.ToString() ?? string.Empty,
    };

    internal static ScriptContent Span(string style, object? value, string? cssClass = null)
    {
        var html = new System.Text.StringBuilder("<span");
        if (cssClass is { Length: > 0 })
        {
            html.Append(" class=\"").Append(WebUtility.HtmlEncode(cssClass)).Append('"');
        }

        if (style.Length > 0)
        {
            // 内联样式而不是类名：导出 HTML 时结果区没有自己的样式表，靠类名会全部失效。
            html.Append(" style=\"").Append(WebUtility.HtmlEncode(style)).Append('"');
        }

        html.Append('>').Append(FormatHtml(value)).Append("</span>");
        return new ScriptContent(html.ToString(), FormatText(value));
    }

    internal static ScriptContent Block(string className, string innerHtml, string plain) =>
        new("<div class=\"" + className + "\">" + innerHtml + "</div>", plain);
}
