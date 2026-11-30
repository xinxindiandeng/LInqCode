namespace LINQPad.Controls;

/// <summary>
/// 原样输出的一段 HTML（参考实现的 <c>Literal</c>）：内容不转义、不解析，直接进结果区。
/// </summary>
/// <remarks>
/// 【信任边界】内容由脚本作者提供，与查询代码同权限 —— 与 <c>Util.RawHtml</c> 一致，
/// 不转义也不净化。外部来源或 AI 生成的内容不得走这条路。
/// <para>
/// 想输出「文字」而不是「标记」请用 <c>Span</c> / <c>Label</c>；它们的构造参数会被转义。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// new Literal("&lt;b&gt;加粗&lt;/b&gt;").Dump();
/// </code>
/// </example>
public class Literal : Control
{
    /// <summary>用一段 HTML 构造，默认包在 <c>span</c> 里。</summary>
    /// <param name="html">原样输出的 HTML。</param>
    public Literal(string html)
        : base("span")
    {
        HtmlElement.InnerHtml = html ?? string.Empty;
    }

    /// <summary>用指定元素名与一段 HTML 构造。</summary>
    /// <param name="htmlElementName">HTML 元素名。</param>
    /// <param name="innerHtml">原样输出的内部 HTML。</param>
    public Literal(string htmlElementName, string innerHtml)
        : base(htmlElementName)
    {
        HtmlElement.InnerHtml = innerHtml ?? string.Empty;
    }

    /// <summary>参考实现会把内容挪进 <c>&lt;head&gt;</c>（用于 <c>&lt;style&gt;</c> / <c>&lt;script&gt;</c>）。</summary>
    /// <remarks>
    /// 本仓库的结果块是一条独立 HTML 片段，没有单独的 <c>&lt;head&gt;</c>；
    /// 浏览器对「位置在内联元素里的 <c>&lt;style&gt;</c>」照样生效，所以这里就地渲染，返回自身以便链式调用。
    /// </remarks>
    public Literal DumpToHtmlHead() => this;
}
