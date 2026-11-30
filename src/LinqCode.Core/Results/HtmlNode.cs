namespace LinqCode.Core.Results;

/// <summary>
/// 「我要自己决定输出长什么样」的标记接口：实现了它的对象被 Dump 时，
/// 直接输出 <see cref="ToHtml"/> 的结果，不再走对象图展开。
/// </summary>
/// <remarks>
/// 【为什么需要这个接口】脚本侧的 <c>Util.Highlight</c> / <c>DumpContainer</c> 这类 API
/// 要能出现在任意表达式里（<c>Util.Highlight("x").Dump()</c>、或者作为最后一行被自动 Dump），
/// 同时又必须输出富文本而不是「一个叫 StyledFragment 的对象，有 3 个属性」。
/// 让它们实现同一个接口，格式化的分派点就只有一处。
/// <para>
/// <b>信任边界与本仓库其他 HTML 输出一致</b>：内容由脚本作者提供，与查询代码同权限，
/// 不转义、不净化。外部来源或 AI 生成的内容不得走这条路。
/// </para>
/// </remarks>
public interface IHtmlContent
{
    /// <summary>结果区里要注入的 HTML 片段。</summary>
    string ToHtml();

    /// <summary>同一内容的纯文本形态（剪贴板兜底、WebView 不可用时使用）。</summary>
    string ToPlainText();
}

/// <summary>对象图里的 HTML 节点：内容原样进结果区，不参与成员展开与深度限制。</summary>
public sealed class HtmlNode : ObjectNode
{
    public HtmlNode(string html, string plainText)
        : base(ObjectNodeKind.Html)
    {
        Html = html ?? string.Empty;
        PlainText = plainText ?? string.Empty;
    }

    public string Html { get; }

    public string PlainText { get; }
}
