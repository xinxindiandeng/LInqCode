using System.Globalization;
using System.Text;
using System.Xml.Linq;
using LinqCode.Arc.Localization;
using LinqCode.Core.Results;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 结果块的收口动作：表格 / 图片 / 文本 / 等宽块各自怎么落成原生块。
/// </summary>
/// <remarks>
/// 与 <see cref="HtmlDumpParser"/> 拆成两个文件只为守「一个文件不超过 300 行」：遍历与分派在主文件，
/// 具体落块在这里，两者共用一个 partial 类，没有额外抽象。
/// </remarks>
internal static partial class HtmlDumpParser
{
    private static void AddTable(List<DocumentResult> items, XElement table, string title)
    {
        var rows = RowsOf(table).ToList();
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

    /// <summary>
    /// 表格的行：直接子元素，或 <c>thead</c> / <c>tbody</c> / <c>tfoot</c> 里的行。
    /// </summary>
    /// <remarks>
    /// 功能层自己写的对象表是「表头行 + 数据行」直挂 <c>table</c> 下，但用户 <c>Util.RawHtml</c>
    /// 写的表格按标准会套 <c>thead</c> / <c>tbody</c> —— 只认直接子元素时那种表格整块是空的。
    /// </remarks>
    private static IEnumerable<XElement> RowsOf(XElement table)
    {
        foreach (var child in table.Elements())
        {
            if (child.Name.LocalName == "tr")
            {
                yield return child;
            }
            else if (child.Name.LocalName is "thead" or "tbody" or "tfoot")
            {
                foreach (var row in child.Elements().Where(element => element.Name.LocalName == "tr"))
                {
                    yield return row;
                }
            }
        }
    }

    private static string[] EnumerateColumns(XElement first)
    {
        var hub = ArcLocalizationHub.Current;
        return Enumerable.Range(0, Math.Max(1, first.Elements().Count()))
                         .Select(index => hub?.Format("Results.Table.Column", (index + 1).ToString(CultureInfo.InvariantCulture))
                             ?? $"列{index + 1}")
                         .ToArray();
    }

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
            AddText(items, title, ArcLocalizationHub.Current?["Results.Image.Undecodable"] ?? "[图片数据无法解码]");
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

    /// <summary>异常块按块分行：<c>pre</c> 里的堆栈保留换行与缩进，其余成员各占一行。</summary>
    private static string ExceptionText(XElement exception)
    {
        var lines = new List<string>();
        foreach (var node in exception.Nodes())
        {
            if (node is XText text)
            {
                var line = Collapse(text.Value);
                if (line.Length > 0)
                {
                    lines.Add(line);
                }

                continue;
            }

            if (node is not XElement child)
            {
                continue;
            }

            if (child.Name.LocalName == "pre")
            {
                var stack = PreformattedText(child).Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n', '\r');
                if (stack.Length > 0)
                {
                    lines.Add(stack);
                }

                continue;
            }

            var collapsed = Collapse(child.Value);
            if (collapsed.Length > 0)
            {
                lines.Add(collapsed);
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>等宽内容：<c>br</c> 还原成换行；只去掉首尾空行，中间的缩进与换行都是信息，不能压。</summary>
    private static void AddPreformatted(List<DocumentResult> items, string title, string text)
    {
        var trimmed = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n', '\r', ' ');
        AddText(items, title, trimmed);
    }

    private static string PreformattedText(XElement element)
    {
        var builder = new StringBuilder();
        Collect(element);
        return builder.ToString();

        void Collect(XElement parent)
        {
            foreach (var node in parent.Nodes())
            {
                if (node is XText text)
                {
                    builder.Append(text.Value);
                }
                else if (node is XElement child)
                {
                    if (child.Name.LocalName == "br")
                    {
                        builder.Append('\n');
                    }
                    else
                    {
                        Collect(child);
                    }
                }
            }
        }
    }

    private static bool HasClass(XElement element, string name) =>
        (element.Attribute("class")?.Value ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(name, StringComparer.Ordinal);

    /// <summary>单元格里的换行与多余空白压成单空格：表格行高要稳定，不能一行被一段折行撑开。</summary>
    private static string Collapse(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
