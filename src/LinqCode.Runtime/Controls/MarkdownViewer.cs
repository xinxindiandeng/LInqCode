namespace LINQPad.Controls;

/// <summary>Markdown 展示控件（参考实现的 <c>MarkdownViewer</c>）：赋值即渲染。</summary>
/// <remarks>
/// 渲染引擎就是 <c>Util.Markdown</c> 用的那个（<c>MarkdownRenderer</c>），所以
/// <c>Util.Markdown("…").Dump()</c> 与 <c>new MarkdownViewer("…").Dump()</c> 出来的是同一套标记 ——
/// 不为控件另写一份解析，免得两处对「强调语法」的认定慢慢走偏。
/// </remarks>
/// <example>
/// <code>
/// new MarkdownViewer("## 小结\n\n- 第一版已跑通").Dump();
/// </code>
/// </example>
public class MarkdownViewer : Control
{
    private string _markdown = string.Empty;

    /// <summary>用 Markdown 源构造。</summary>
    /// <param name="markdown">Markdown 文本。</param>
    public MarkdownViewer(string markdown)
        : base("div")
    {
        CssClass = "lp-md";
        Markdown = markdown;
    }

    /// <summary>Markdown 源。赋值会立刻重新渲染。</summary>
    public string Markdown
    {
        get => _markdown;
        set
        {
            _markdown = value ?? string.Empty;
            HtmlElement.InnerHtml = MarkdownRenderer.ToHtml(_markdown);
        }
    }

    /// <summary>渲染后的 HTML（只读）。</summary>
    public string Html => HtmlElement.InnerHtml ?? string.Empty;
}
