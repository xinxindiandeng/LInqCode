using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LinqCode.Core.Results;

/// <summary>
/// 「折叠结果到 N 层嵌套」的唯一实现（对应参考实现的 6 条
/// <c>Collapse Results To 0..4 Nesting Levels</c> / <c>Show All Result Nesting Levels</c>）。
/// </summary>
/// <remarks>
/// 【为什么改 HTML 而不是改 ObjectNode】跑完之后两端手里只有字符串：WPF 把 HTML 原样交给 WebView，
/// Arc 再把 HTML 解析成表格，原始 <see cref="ObjectNode"/> 树早就丢了。为了「折一下」去重跑查询
/// 既慢又有副作用，所以这里对渲染好的 HTML 做一次结构改写 —— 两端拿到的仍是同一份内核输出，
/// 「一边折了、一边没折」这种分叉不可能发生。
/// <para>
/// 深度口径：<c>div.lp-dump</c> 里第一层 <c>table.lp-table</c> 算 <b>0 层</b>，表格单元格里的表格算 1 层，
/// 以此类推。折到 0 层 = 只留顶层表格，所有对象成员变成 <c>名字 {成员数}</c> 的占位。
/// </para>
/// <para>
/// 占位里的 <c>{n}</c>：对象表是成员数，列表是元素数 —— 与 JSON 记法同形，不需要为它配一套本地化文案。
/// </para>
/// </remarks>
public static class ResultNesting
{
    /// <summary>「展开所有嵌套层级」：什么都不改（返回原字符串，逐字节一致）。</summary>
    public const int ShowAll = -1;

    /// <summary>层数上限。参考实现只给到 4 层，再多也没人用鼠标数。</summary>
    public const int MaxLevel = 4;

    /// <summary>
    /// 遍历递归上限。层级只到 4，但 div 包装层可以任意深：畸形 HTML 的深嵌套会把递归打穿
    /// （StackOverflow 不可捕获）。64 层足够覆盖任何正常排版，超出的一支原样保留。
    /// </summary>
    private const int MaxRecursion = 64;

    /// <summary>占位元素上的类名：两端样式表都认这一个名字。</summary>
    public const string CollapsedClass = "lp-collapsed";

    /// <summary>折叠层级里用来记「这一格本来在第几层」的标记，验收与样式钩子都读它。</summary>
    public const string DepthAttribute = "data-lp-nest";

    /// <summary>把层级夹进合法区间；<see cref="ShowAll"/> 原样保留。</summary>
    public static int Clamp(int level) =>
        level == ShowAll ? ShowAll : Math.Clamp(level, 0, MaxLevel);

    /// <summary>
    /// 按 <paramref name="level"/> 折叠一份结果 HTML。
    /// </summary>
    /// <param name="html">一段 <c>lp-dump</c> HTML（<c>ResultChunk.Html</c> 的原文）。</param>
    /// <param name="level">0-4 或 <see cref="ShowAll"/>。</param>
    /// <returns>
    /// 折叠后的 HTML。无法处理时（空白、非良构 XML、没折到任何东西）原样返回入参 ——
    /// 结果区不能因为点了一条菜单命令就变成空白或换一份不一样的排版。
    /// </returns>
    public static string Apply(string? html, int level)
    {
        if (string.IsNullOrEmpty(html))
        {
            return html ?? string.Empty;
        }

        var target = Clamp(level);
        if (target == ShowAll)
        {
            return html;
        }

        XElement root;
        try
        {
            // 一个块里可能并排多个根元素，外面套一层再解析（与 HtmlDumpParser 同一处理）。
            root = XDocument.Parse("<lp-root>" + html + "</lp-root>", LoadOptions.PreserveWhitespace).Root!;
        }
        catch (XmlException)
        {
            // 手写或第三方 HTML 未必是良构 XML（<br> 不闭合、&nbsp; 未定义实体）：
            // 折不了就原样交回去，宁可这一条命令没效果，也不能把结果区弄坏。
            return html;
        }

        // 没折到任何东西时也要返回原串：重新序列化会改写属性引号与空白，
        // 白白让「折到 4 层」看起来像改动了什么。
        return Fold(root, target) ? Serialize(root) : html;
    }

    /// <summary>
    /// 在**已经解析好的**元素树上做折叠，返回是否真的替换过。
    /// </summary>
    /// <param name="root">已经套好外层容器的根元素（内容会被就地改写）。</param>
    /// <param name="level">0-4 或 <see cref="ShowAll"/>（后者什么都不做）。</param>
    /// <remarks>
    /// 给「已经为了别的原因解析过一遍」的调用方用：Arc 的 <c>HtmlDumpParser</c> 要把 HTML
    /// 还原成原生表格，本来就得 <c>XDocument.Parse</c> 一次；再走 <see cref="Apply(string, int)"/>
    /// 等于同一份 HTML 解析两遍。折不了的情况由调用方按自己的降级策略处理。
    /// </remarks>
    public static bool Fold(XElement root, int level)
    {
        ArgumentNullException.ThrowIfNull(root);
        var target = Clamp(level);
        return target != ShowAll && Collapse(root, depth: -1, recursion: 0, target);
    }

    /// <summary>深度优先走一遍，把超过层级的表格换成占位；返回是否真的替换过。</summary>
    /// <remarks>
    /// 两处防御：①<paramref name="recursion"/> 限制遍历深度 —— 表格层级最多 4 层，但 div 包装层
    /// 可以任意深，畸形或恶意构造的 HTML 能把递归打穿（StackOverflow 不可捕获，进程直接没）；
    /// ②替换动作攒到循环结束后统一执行 —— 边遍历边 <c>ReplaceWith</c> 会改到正在枚举的集合，
    /// 为此复制一份子元素数组又会在每个节点上分配一次。
    /// </remarks>
    private static bool Collapse(XElement parent, int depth, int recursion, int level)
    {
        if (recursion > MaxRecursion)
        {
            // 走到这里说明 HTML 的包装层深得不正常：放弃这一支，保留原样比炸掉进程好。
            return false;
        }

        var changed = false;
        List<(XElement Node, XElement Replacement)>? pending = null;
        foreach (var child in parent.Elements())
        {
            if (IsTable(child))
            {
                if (depth + 1 > level)
                {
                    (pending ??= []).Add((child, Summary(child, depth + 1)));
                    changed = true;
                    continue;
                }

                changed |= Collapse(child, depth + 1, recursion + 1, level);
                continue;
            }

            changed |= Collapse(child, depth, recursion + 1, level);
        }

        if (pending is not null)
        {
            foreach (var (node, replacement) in pending)
            {
                node.ReplaceWith(replacement);
            }
        }

        return changed;
    }

    private static bool IsTable(XElement element) =>
        element.Name.LocalName == "table" && HasClass(element, "lp-table");

    /// <summary>类名按空格拆开精确比对（<c>Split</c>+LINQ 会在每个元素上分配一次数组）。</summary>
    private static bool HasClass(XElement element, string name)
    {
        var value = element.Attribute("class")?.Value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var start = 0;
        while (start < value.Length)
        {
            while (start < value.Length && value[start] == ' ')
            {
                start++;
            }

            var end = value.IndexOf(' ', start);
            if (end < 0)
            {
                end = value.Length;
            }

            if (end - start == name.Length
                && string.CompareOrdinal(value, start, name, 0, name.Length) == 0)
            {
                return true;
            }

            start = end + 1;
        }

        return false;
    }

    /// <summary>造一个 <c>名字 {n}</c> 占位。</summary>
    private static XElement Summary(XElement table, int depth)
    {
        // data-lp-name 是格式化器写的「这块表格叫什么」（成员名优先，顶层退回类型名）；
        // data-lp-type 只有老版本 HTML 才会有。两者都没有时退回表头第一格。
        var name = table.Attribute("data-lp-name")?.Value ?? table.Attribute("data-lp-type")?.Value;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = GuessName(table);
        }

        // 只数直接子行：嵌套表格的行属于别的层级，算进来会让「{n}」大一圈。
        var rows = table.Elements().Count(element => element.Name.LocalName == "tr");
        var count = Math.Max(0, rows - 1);

        var text = string.IsNullOrWhiteSpace(name)
            ? "{" + count.ToString(CultureInfo.InvariantCulture) + "}"
            : name + " {" + count.ToString(CultureInfo.InvariantCulture) + "}";

        return new XElement(
            "span",
            new XAttribute("class", CollapsedClass),
            new XAttribute(DepthAttribute, depth.ToString(CultureInfo.InvariantCulture)),
            text);
    }

    private static string? GuessName(XElement table)
    {
        var header = table.Elements().FirstOrDefault(element => element.Name.LocalName == "tr");
        var cell = header?.Elements().FirstOrDefault(element => element.Name.LocalName is "th" or "td");
        var text = cell is null ? null : CompactText(cell.Value);
        return string.IsNullOrWhiteSpace(text) || text == "#" ? null : text;
    }

    /// <summary>压掉多余空白：占位是一行，行高要稳定。</summary>
    private static string CompactText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Serialize(XElement root)
    {
        var builder = new StringBuilder();
        foreach (var node in root.Nodes())
        {
            builder.Append(node.ToString(SaveOptions.DisableFormatting));
        }

        return builder.ToString();
    }
}
