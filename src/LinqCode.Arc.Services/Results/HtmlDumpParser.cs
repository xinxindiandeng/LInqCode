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
internal static class HtmlDumpParser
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
        if (document.Root is not null)
        {
            Visit(items, document.Root, title, depth: 0);
        }

        return items.Count > 0 ? items : [new TextResult(title, string.Empty)];
    }

    /// <summary>
    /// 按自家的标记逐层展开。只认识三种东西：表格、异常块、其余文本。
    /// </summary>
    private static void Visit(List<DocumentResult> items, XElement parent, string title, int depth)
    {
        if (depth > 8)
        {
            return;
        }

        foreach (var child in parent.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "table":
                    AddTable(items, child, title);
                    break;
                case "div" when HasClass(child, "lp-title"):
                    // 标题已经由块标题显示了一次，这里跳过，避免同一行字出现两遍。
                    break;
                case "div" when HasClass(child, "lp-exception"):
                    items.Add(new ErrorResult(title, Collapse(child.Value)));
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
                case "pre" or "code":
                    // 等宽块的内容本来就有换行语义：压成一行会把栈、代码、多行文本挤成一句。
                    // 文本块最终渲染成 <pre>，换行能原样保留。
                    AddPreformatted(items, title, child.Value);
                    break;
                case "summary":
                    AddText(items, title, Collapse(child.Value));
                    break;
                case "details":
                    // Arc 没有折叠控件：内容全部展开（比折叠着看不见更有用），
                    // 有子元素就逐层下钻，否则把文字收下。
                    if (child.HasElements)
                    {
                        Visit(items, child, title, depth + 1);
                    }
                    else
                    {
                        AddText(items, title, Collapse(child.Value));
                    }

                    break;
                case "a":
                    AddLink(items, title, child);
                    break;
                case "hr":
                    // 分隔线在块式结果里没有对应的视觉元素，跳过而不是输出一条空文本。
                    break;
                case "p" or "li" or "ul" or "ol" or "blockquote" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    if (child.HasElements)
                    {
                        Visit(items, child, title, depth + 1);
                    }
                    else
                    {
                        AddText(items, title, Collapse(child.Value));
                    }

                    break;
                case "div" or "span":
                    // lp-dump / lp-note / 其它包装层：有子元素就继续下钻，没有就把文字收下。
                    if (child.HasElements)
                    {
                        Visit(items, child, title, depth + 1);
                    }
                    else
                    {
                        AddText(items, title, Collapse(child.Value));
                    }

                    break;
                default:
                    AddText(items, title, Collapse(child.Value));
                    break;
            }
        }
    }

    private static void AddTable(List<DocumentResult> items, XElement table, string title)
    {
        var rows = table.Elements().Where(element => element.Name.LocalName == "tr").ToList();
        if (rows.Count == 0)
        {
            return;
        }

        // 表头只认第一行里真正是 th 的单元格；没有 th 的表格（理论上不会有）按列数编号。
        var first = rows[0];
        var headerCells = first.Elements().Where(cell => cell.Name.LocalName == "th").ToList();
        var hasHeader = headerCells.Count > 0;

        var headers = hasHeader
            ? headerCells.Select(cell => Collapse(cell.Value)).ToArray()
            : EnumerateColumns(first);

        var body = (hasHeader ? rows.Skip(1) : rows)
            .Select(row => row.Elements()
                              .Where(cell => cell.Name.LocalName is "td" or "th")
                              .Select(cell => Collapse(cell.Value))
                              .ToArray())
            .ToArray();

        items.Add(GridLayout.Build(
            title,
            headers,
            body.Select(cells => (IReadOnlyList<string?>)cells).ToArray()));
    }

    private static string[] EnumerateColumns(XElement first) =>
        Enumerable.Range(0, Math.Max(1, first.Elements().Count()))
                  .Select(index => $"列{index + 1}")
                  .ToArray();

    /// <summary>
    /// 内嵌 data URI 的图片 → 原生图片块；其它 <c>src</c>（外链 / 相对路径）只留 alt 文字。
    /// </summary>
    /// <remarks>
    /// 功能层只发 data URI，所以这里不需要「去磁盘或网上取图」的分支 ——
    /// 真出现外链时退成文字，比显示一个裂图更像样的失败。
    /// </remarks>
    private static void AddImage(List<DocumentResult> items, XElement img, string title)
    {
        var src = img.Attribute("src")?.Value;
        if (src is null || !src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            AddText(items, title, img.Attribute("alt")?.Value ?? string.Empty);
            return;
        }

        var comma = src.IndexOf(',');
        var meta = comma > 5 ? src[5..comma] : string.Empty;
        if (comma < 0 || !meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
        {
            AddText(items, title, img.Attribute("alt")?.Value ?? string.Empty);
            return;
        }

        // 解码前先按 base64 长度算上界：第三方 HTML 也可能塞进来一张几百 MB 的图，
        // 先分配字节数组再判断等于把内存问题留到最坏的时刻。
        var payload = src.Length - comma - 1;
        if (ImagePayload.DecodedUpperBound(payload) > ImagePayload.MaxBytes)
        {
            AddText(items, title, ImagePayload.DescribeLimit(ImagePayload.DecodedUpperBound(payload)));
            return;
        }

        try
        {
            items.Add(new ImageResult(
                title,
                Convert.FromBase64String(src[(comma + 1)..]),
                meta[..^";base64".Length]));
        }
        catch (FormatException)
        {
            // 坏 base64 只坏这一块：给一句提示，别让后续块一起消失。
            AddText(items, title, "[图片数据无法解码]");
        }
    }

    private static void AddText(List<DocumentResult> items, string title, string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        items.Add(new TextResult(title, text));
    }

    /// <summary>等宽内容：只去掉首尾空行，中间的缩进与换行都是信息，不能压。</summary>
    private static void AddPreformatted(List<DocumentResult> items, string title, string text)
    {
        var trimmed = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n', '\r', ' ');
        AddText(items, title, trimmed);
    }

    /// <summary>
    /// 链接：Arc 的结果块没有可点击元素，但把目标地址写在文字后面，
    /// 至少能让用户复制到浏览器里 —— 比只剩一句「站点」有用。
    /// </summary>
    private static void AddLink(List<DocumentResult> items, string title, XElement anchor)
    {
        var text = Collapse(anchor.Value);
        var href = anchor.Attribute("href")?.Value;

        if (string.IsNullOrWhiteSpace(href) || string.Equals(href, text, StringComparison.Ordinal))
        {
            AddText(items, title, text);
            return;
        }

        AddText(items, title, text.Length == 0 ? href : $"{text} ({href})");
    }

    private static bool HasClass(XElement element, string name) =>
        (element.Attribute("class")?.Value ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(name, StringComparer.Ordinal);

    /// <summary>单元格里的换行与多余空白压成单空格：表格行高要稳定，不能一行被一段折行撑开。</summary>
    private static string Collapse(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
