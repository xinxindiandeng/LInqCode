using System.Text;
using System.Xml;
using System.Xml.Linq;
using LinqCode.Core.Results;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 把功能层写出的 HTML 结果块还原成原生块（表格 / 文本 / 异常）。
/// </summary>
/// <remarks>
/// 为什么要解析而不是显示原文：HTML 是功能层为「WebView 宿主」准备的产物，WPF 版用 WebView2 渲染；
/// Avalonia 没有配套的 WebView（引 WebView2 就把跨平台废了），直接显示字符串就只剩一个 <c>[</c>。
/// 这些标记是自家 <c>HtmlResultsFormatter</c> 生成的、结构固定且闭合良好，所以按结构解析是安全的；
/// 解析失败时退回纯文本——宁可难看，也不能把结果吞掉。
/// <para>
/// 已知取舍：单元格里的嵌套表格会被压平成一行文本（<c>XElement.Value</c> 的语义）。
/// 嵌套对象要还原成可展开的树，得先给功能层补一个结构化载荷，不在这一轮范围内。
/// 但「折叠到 N 层」正好把那个压平结果变短：超过层级的表格在内核里已经换成
/// <c>类型 {n}</c> 占位，压平后就是 <c>Customer {3}</c> 这样的短文本（见 <see cref="ResultNesting"/>）。
/// </para>
/// </remarks>
internal static partial class HtmlDumpParser
{
    /// <summary>把一份 <c>lp-dump</c> HTML 拆成若干结果块。</summary>
    /// <param name="html">结果 HTML 原文。</param>
    /// <param name="title">块标题。</param>
    /// <param name="level">
    /// 嵌套折叠层级（<see cref="ResultNesting.ShowAll"/> 表示原样）。折叠在内核里先做，
    /// 解析这段代码不需要知道「层」是什么 —— 与 WPF 端拿到的是同一份 HTML。
    /// </param>
    public static IReadOnlyList<DocumentResult> Parse(
        string html,
        string title,
        int level = ResultNesting.ShowAll)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [new TextResult(title, string.Empty)];
        }

        XDocument document;
        try
        {
            // 一个块里可能并排多个根元素（标题 div + 内容 div），外面套一层再解析，避免「不是合法 XML」的误判。
            document = XDocument.Parse("<lp-root>" + html + "</lp-root>", LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            // 结构不合预期（例如以后换了格式化器）：原文照给，至少能看到内容。
            return [new TextResult(title, html)];
        }

        // 折叠在已经解析好的树上做：走 ResultNesting.Apply 等于把同一份 HTML 再解析一遍，
        // 大 Dump 上这是两倍解析成本（折叠本身只改几处节点）。
        if (level != ResultNesting.ShowAll && document.Root is { } root)
        {
            ResultNesting.Fold(root, level);
        }

        var items = new List<DocumentResult>();
        if (document.Root is { } body)
        {
            // 控件块由结果区自己画控件（见 HtmlDumpParser.Controls.cs）；其余块仍按文字/表格还原。
            if (HasControls(body))
            {
                AddControls(items, body, title);
            }
            else
            {
                Visit(items, body, title, depth: 0);
            }
        }

        return items.Count > 0 ? items : [new TextResult(title, string.Empty)];
    }

    /// <summary>
    /// 按自家的标记逐层展开：表格 / 图片 / 等宽块是结构，其余按行内文字收。
    /// </summary>
    /// <remarks>
    /// 必须按节点遍历，不能只遍历子元素：块级元素里常混着文字与行内标签
    /// （<c>&lt;p&gt;正文 &lt;strong&gt;粗体&lt;/strong&gt; 与 &lt;code&gt;代码&lt;/code&gt;&lt;/p&gt;</c>），
    /// 只认子元素会把「正文」「与」这类纯文本节点整段丢掉 —— 前端渲染出来就只剩加粗片段。
    /// </remarks>
    private static void Visit(List<DocumentResult> items, XElement parent, string title, int depth)
    {
        if (depth > 8)
        {
            return;
        }

        var pending = new StringBuilder();

        // 一段行内文字收完才落成一块：标题 / 正文里夹着 <strong>、<code> 时，用户看到的应是一句话。
        void Flush()
        {
            var text = pending.ToString().Trim('\n', ' ');
            if (text.Length > 0)
            {
                items.Add(new TextResult(title, text));
            }

            pending.Clear();
        }

        // 空白只沿用源里真实存在的：旧实现每收一段就硬塞一个空格，
        // 把「这是<strong>粗体</strong>。」拼成「这是 粗体 。」。
        void AppendText(string raw)
        {
            foreach (var character in raw)
            {
                if (char.IsWhiteSpace(character))
                {
                    if (pending.Length > 0 && pending[^1] is not (' ' or '\n'))
                    {
                        pending.Append(' ');
                    }

                    continue;
                }

                pending.Append(character);
            }
        }

        void AppendBreak()
        {
            while (pending.Length > 0 && pending[^1] == ' ')
            {
                pending.Length--;
            }

            pending.Append('\n');
        }

        void AppendInline(XElement element, int inlineDepth)
        {
            if (inlineDepth > 16)
            {
                AppendText(element.Value);
                return;
            }

            switch (element.Name.LocalName)
            {
                case "br":
                    AppendBreak();
                    break;
                case "a":
                    AppendText(AnchorText(element));
                    break;
                default:
                    foreach (var node in element.Nodes())
                    {
                        if (node is XText text)
                        {
                            AppendText(text.Value);
                        }
                        else if (node is XElement nested)
                        {
                            AppendInline(nested, inlineDepth + 1);
                        }
                    }

                    break;
            }
        }

        foreach (var node in parent.Nodes())
        {
            if (node is XText textNode)
            {
                AppendText(textNode.Value);
                continue;
            }

            if (node is not XElement child)
            {
                continue; // 注释与处理指令
            }

            if (!IsStructural(child))
            {
                AppendInline(child, inlineDepth: 0);
                continue;
            }

            Flush();
            switch (child.Name.LocalName)
            {
                case "table":
                    AddTable(items, child, title);
                    break;
                case "div" when HasClass(child, "lp-title"):
                    // 标题已经由块标题显示了一次，这里跳过，避免同一行字出现两遍。
                    break;
                case "div" when HasClass(child, "lp-exception"):
                    items.Add(new ErrorResult(title, ExceptionText(child)));
                    break;
                case "img":
                    AddImage(items, child, title);
                    break;
                case "div" when HasClass(child, "lp-hrun"):
                    // 横向排列在 Arc 没有对应的原生布局（结果块是纵向堆叠的），
                    // 把这一行的文字并成一块，至少保留「同一行输出的是一组」这个语义。
                    var line = string.Join(
                        "  ",
                        child.DescendantNodes()
                             .OfType<XText>()
                             .Select(node => Collapse(node.Value))
                             .Where(text => text.Length > 0));
                    if (line.Length > 0)
                    {
                        items.Add(new TextResult(title, line));
                    }

                    break;
                case "pre":
                    // 等宽块的内容本来就有换行语义：压成一行会把栈、代码、多行文本挤成一句。
                    // 文本块最终渲染成 <pre>，换行能原样保留。
                    AddPreformatted(items, title, PreformattedText(child));
                    break;
                case "summary":
                    AddText(items, title, Collapse(child.Value));
                    break;
                case "hr":
                    // 分隔线在块式结果里没有对应的视觉元素，跳过而不是输出一条空文本。
                    break;
                default:
                    // 块级容器（div / details / p / li / ul / ol / blockquote / h1–h6）：
                    // 内容逐层下钻，文字由内层的文本节点收。
                    Visit(items, child, title, depth + 1);
                    break;
            }
        }

        Flush();
    }

    /// <summary>结构元素：要单独成块（或单独下钻）的；其余（strong / em / code / span / br…）都算行内。</summary>
    /// <remarks>
    /// 用「认识的结构白名单」而不是「行内黑名单」：功能层以后新增标记时，未知标签默认按文字收下，
    /// 漏掉一整段内容的代价比多一块文本大得多。
    /// </remarks>
    private static bool IsStructural(XElement element) => element.Name.LocalName is
        "table" or "img" or "pre" or "div" or "details" or "summary" or "hr"
        or "p" or "li" or "ul" or "ol" or "blockquote"
        or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
        or "figure" or "figcaption" or "section" or "article" or "header" or "footer"
        or "main" or "aside" or "nav" or "dl" or "dt" or "dd" or "address";

    private static string AnchorText(XElement anchor)
    {
        var text = Collapse(anchor.Value);
        var href = anchor.Attribute("href")?.Value;

        if (string.IsNullOrWhiteSpace(href) || string.Equals(href, text, StringComparison.Ordinal))
        {
            return text;
        }

        return text.Length == 0 ? href : $"{text} ({href})";
    }
}
