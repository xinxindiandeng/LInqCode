using System.Net;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

public sealed partial class HtmlResultsFormatter : IResultsFormatter
{
    // 表格形态：异常、匿名类型行、同构对象转表头。判定与渲染必须同片，否则列数与单元格数会错位。
    private static void RenderException(ObjectNode node, FormatOptions options, StringBuilder builder, int depth)
    {
        builder.Append("<div class=\"lp-exception\">");
        builder.Append("<div class=\"lp-ex-type\">")
            .Append(WebUtility.HtmlEncode(node.TypeName ?? "Exception"))
            .Append("</div>");
        foreach (var member in node.Members)
        {
            if (member.MemberName == "StackTrace" && member is ScalarNode stack)
            {
                builder.Append("<pre>").Append(WebUtility.HtmlEncode(stack.Text)).Append("</pre>");
            }
            else
            {
                builder.Append("<div><span class=\"lp-key\">")
                    .Append(WebUtility.HtmlEncode(member.MemberName ?? string.Empty))
                    .Append(":</span>");
                Render(member, options, builder, depth + 1);
                builder.Append("</div>");
            }
        }

        builder.Append("</div>");
    }

    /// <summary>编译器生成的匿名类型名形如 <c>&lt;&gt;f__AnonymousType0`2</c>，不能直接展示给用户。</summary>
    /// <remarks>保持 internal：网格载荷的判定要跟这里的渲染条件一致（同一份横表，两种出口）。</remarks>
    internal static bool IsAnonymousTypeName(string? typeName) =>
        typeName is not null && typeName.Contains("f__AnonymousType", StringComparison.Ordinal);

    /// <summary>顶层匿名对象渲染成一行横表：成员名当表头，与列表的列头同一套读法。</summary>
    private static void RenderAnonymousObjectRow(
        ObjectNode obj,
        FormatOptions options,
        StringBuilder builder,
        int depth)
    {
        // 不打 data-lp-name：顶层表格不会进折叠占位，而这里没有可读的名字（成员名已被表头占用）。
        builder.Append("<table class=\"lp-table\"><tr>");
        foreach (var member in obj.Members)
        {
            builder.Append("<th>").Append(WebUtility.HtmlEncode(member.MemberName ?? string.Empty)).Append("</th>");
        }

        builder.Append("</tr><tr>");
        foreach (var member in obj.Members)
        {
            builder.Append("<td>");
            Render(member, options, builder, depth + 1);
            builder.Append("</td>");
        }

        builder.Append("</tr></table>");
        AppendCountNote(obj, builder);
    }

    private static void AppendCountNote(ObjectNode node, StringBuilder builder)
    {
        if (!node.IsTruncated)
        {
            return;
        }

        builder.Append("<div class=\"lp-note\">")
            .Append(WebUtility.HtmlEncode(node.TruncationNote ?? "[已截断]"))
            .Append("</div>");
    }

    /// <summary>同构对象列表的列名；不能铺成表（含非对象元素 / 超过 12 列）返回 <c>null</c>。</summary>
    /// <remarks>保持 internal：网格载荷的列判定要跟 HTML 表格同源，否则列数与单元格数会错位。</remarks>
    internal static string[]? TryGetColumns(IReadOnlyList<ObjectNode> items)
    {
        const int maxColumns = 12;
        var columns = new List<string>();
        foreach (var item in items)
        {
            if (item is not ObjectNode { Kind: ObjectNodeKind.Object } obj)
            {
                return null;
            }

            foreach (var member in obj.Members)
            {
                // 非标量成员（嵌套对象 / 子列表）同样要成列：以前只收标量，
                // Dump 一批「订单 + 客户对象」时客户那一列会整列凭空消失 —— 不是隐藏，是数据丢了。
                if (member.MemberName is { } name && !columns.Contains(name))
                {
                    if (columns.Count >= maxColumns)
                    {
                        return null;
                    }

                    columns.Add(name);
                }
            }
        }

        return columns.Count == 0 ? null : columns.ToArray();
    }

    /// <summary>
    /// 给表格打上「这块表格叫什么」：折叠成 <c>名字 {n}</c> 占位时要用它，HTML 里没有第二处能取到。
    /// </summary>
    /// <remarks>
    /// 成员名优先于类型名：嵌套对象在结果里的身份是「客户」这个成员名，而匿名类型的 CLR 名字是
    /// <c>&lt;&gt;f__AnonymousType1`2</c> —— 直接写进占位等于给人看乱码。顶层节点没有成员名，才退回类型名。
    /// </remarks>
    private static void AppendNameAttribute(ObjectNode node, StringBuilder builder)
    {
        var name = node.MemberName ?? node.TypeName;
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        builder.Append(" data-lp-name=\"").Append(WebUtility.HtmlEncode(name)).Append('"');
    }
}
