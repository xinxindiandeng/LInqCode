using System.Xml;
using System.Xml.Linq;

namespace Lp.Arc.Services.Results;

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
/// </para>
/// </remarks>
internal static class HtmlDumpParser
{
    /// <summary>把一份 <c>lp-dump</c> HTML 拆成若干结果块。</summary>
    public static IReadOnlyList<DocumentResult> Parse(string html, string title)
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

    private static void AddText(List<DocumentResult> items, string title, string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        items.Add(new TextResult(title, text));
    }

    private static bool HasClass(XElement element, string name) =>
        (element.Attribute("class")?.Value ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(name, StringComparer.Ordinal);

    /// <summary>单元格里的换行与多余空白压成单空格：表格行高要稳定，不能一行被一段折行撑开。</summary>
    private static string Collapse(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
