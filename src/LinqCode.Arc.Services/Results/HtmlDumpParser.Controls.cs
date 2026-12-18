using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 控件块（<c>HtmlResultsFormatter</c> 产出的 <c>data-lp-ctl</c> 元素）→ 原生控件节点。
/// </summary>
/// <remarks>
/// 【为什么单独一条解析路径】控件 HTML 的形状与表格/文本完全不同：控件自己是自闭合元素、
/// 勾选框还套着 <c>span &gt; input + label</c>。塞进 <see cref="Visit"/> 会把「控件」解析成
/// 一行拼接文字（旧行为实测：<c>打招呼记住我甲乙文档</c>），所以带 <c>data-lp-ctl</c> 的块
/// 直接走这里，其余块仍走原路径 —— 互不影响。
/// </remarks>
internal static partial class HtmlDumpParser
{
    /// <summary>根下是否有控件：有就走控件路径，没有就走原来的文本/表格路径。</summary>
    private static bool HasControls(XElement root) =>
        root.Descendants().Any(element => element.Attribute("data-lp-ctl") is not null);

    /// <summary>
    /// 把控件块拆成「文字块 + 控件组」：相邻控件并成一组（横排），文字单独成块。
    /// </summary>
    private static void AddControls(List<DocumentResult> items, XElement root, string title)
    {
        var nodes = new List<ControlNode>();
        var pending = new StringBuilder();

        void FlushText()
        {
            var text = pending.ToString().Trim(' ', '\n');
            pending.Clear();
            if (text.Length > 0)
            {
                items.Add(new TextResult(title, text));
            }
        }

        void FlushNodes()
        {
            if (nodes.Count == 0)
            {
                return;
            }

            items.Add(new ControlResult(title, [.. nodes]));
            nodes.Clear();
        }

        // 控件块里的零散文字都是标签级的（按钮旁边的说明），不需要保留换行语义。
        void Append(string raw)
        {
            foreach (var character in raw)
            {
                if (char.IsWhiteSpace(character))
                {
                    if (pending.Length > 0 && pending[^1] != ' ')
                    {
                        pending.Append(' ');
                    }

                    continue;
                }

                pending.Append(character);
            }
        }

        void Walk(XElement parent, int depth)
        {
            if (depth > 8)
            {
                return;
            }

            foreach (var node in parent.Nodes())
            {
                if (node is XText text)
                {
                    Append(text.Value);
                    continue;
                }

                if (node is not XElement child)
                {
                    continue;
                }

                // 能认的控件：先落掉前面的文字，再攒进当前控件组。
                if (child.Attribute("data-lp-ctl") is not null && TryCreateNode(child, out var control))
                {
                    FlushText();
                    nodes.Add(control);
                    continue;
                }

                if (HasClass(child, "lp-title"))
                {
                    // 块标题已经显示过一次。
                    continue;
                }

                switch (child.Name.LocalName)
                {
                    case "table":
                        FlushText();
                        FlushNodes();
                        AddTable(items, child, title);
                        break;
                    case "img":
                        FlushText();
                        FlushNodes();
                        AddImage(items, child, title);
                        break;
                    case "pre":
                        FlushText();
                        FlushNodes();
                        AddPreformatted(items, title, PreformattedText(child));
                        break;
                    case "a" when child.Attribute("href") is { Value.Length: > 0 } href:
                        // 纯外链（没有 data-lp-ctl）：仍然是控件组里的一枚链接。
                        FlushText();
                        nodes.Add(new HyperlinkNode(string.Empty, Collapse(child.Value), href.Value));
                        break;
                    case "br":
                        FlushText();
                        break;
                    default:
                        // 未知容器（含认不出的 data-lp-ctl）：下钻，内容一条不丢。
                        Walk(child, depth + 1);
                        break;
                }
            }
        }

        Walk(root, 0);
        // 末尾的文字排在控件组之后：先落组再落文字，顺序才是文档顺序。
        FlushNodes();
        FlushText();
    }

    /// <summary>把一个元素翻译成控件节点；不认识时返回 <see langword="false"/>（调用方下钻）。</summary>
    private static bool TryCreateNode(XElement element, out ControlNode node)
    {
        node = null!;
        var id = element.Attribute("data-lp-ctl")!.Value;
        if (id.Length == 0)
        {
            return false;
        }

        switch (element.Name.LocalName)
        {
            case "input":
                switch (element.Attribute("type")?.Value)
                {
                    case "text":
                        node = new TextBoxNode(id, element.Attribute("value")?.Value ?? string.Empty, false, false);
                        return true;
                    case "password":
                        node = new TextBoxNode(id, element.Attribute("value")?.Value ?? string.Empty, true, false);
                        return true;
                    case "range":
                        node = new RangeNode(
                            id,
                            IntAttribute(element, "min", 0),
                            IntAttribute(element, "max", 100),
                            IntAttribute(element, "value", 0),
                            Math.Max(IntAttribute(element, "step", 1), 1));
                        return true;
                    case "file":
                        node = new FileNode(id, element.Attribute("data-lp-file")?.Value ?? string.Empty);
                        return true;
                    default:
                        return false;
                }

            case "button":
                node = new ButtonNode(id, Collapse(element.Value));
                return true;

            case "textarea":
                // textarea 的文本在元素内容里（不是 value 属性），与原控件一致。
                node = new TextBoxNode(id, element.Value.Trim('\n', '\r'), false, true);
                return true;

            case "select":
            {
                var options = element.Elements()
                    .Where(option => option.Name.LocalName == "option")
                    .Select(option => Collapse(option.Value))
                    .ToArray();
                if (element.Attribute("multiple") is not null)
                {
                    var selected = element.Elements()
                        .Where(option => option.Name.LocalName == "option")
                        .Select((option, index) => (option, index))
                        .Where(pair => pair.option.Attribute("selected") is not null)
                        .Select(pair => pair.index)
                        .ToArray();
                    node = new MultiSelectNode(id, options, selected);
                    return true;
                }

                var selectedIndex = element.Elements()
                    .Where(option => option.Name.LocalName == "option")
                    .Select((option, index) => (option, index))
                    .Where(pair => pair.option.Attribute("selected") is not null)
                    .Select(pair => pair.index)
                    .DefaultIfEmpty(-1)
                    .First();
                node = new SelectNode(id, options, selectedIndex);
                return true;
            }

            case "span":
            {
                // 勾选框 / 单选框的外层：data-lp-ctl 挂在外层，真正可点的 input 与文字 label 在里边。
                var input = element.Elements().FirstOrDefault(child => child.Name.LocalName == "input");
                var kind = input?.Attribute("type")?.Value;
                if (kind is not ("checkbox" or "radio"))
                {
                    return false;
                }

                var text = Collapse(
                    element.Elements().FirstOrDefault(child => child.Name.LocalName == "label")?.Value
                    ?? string.Empty);
                var isChecked = input!.Attribute("checked") is not null;
                node = kind == "radio"
                    ? new RadioNode(id, text, isChecked, input.Attribute("name")?.Value ?? string.Empty)
                    : new CheckNode(id, text, isChecked);
                return true;
            }

            case "a":
                // 带回调的链接：没有 href，点一下回传 Click。
                node = new HyperlinkNode(id, Collapse(element.Value), element.Attribute("href")?.Value);
                return true;

            default:
                return false;
        }
    }

    private static int IntAttribute(XElement element, string name, int fallback) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}
