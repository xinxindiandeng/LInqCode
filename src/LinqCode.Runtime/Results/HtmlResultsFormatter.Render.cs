using System.Net;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

public sealed partial class HtmlResultsFormatter : IResultsFormatter
{
    // 递归渲染：统一入口 + 标量 + 列表 + 对象。缩进层级只在这里推进。
    private static void Render(ObjectNode node, FormatOptions options, StringBuilder builder, int depth)
    {
        if (depth > options.MaxDepth)
        {
            builder.Append("<span class=\"lp-note\">[…]</span>");
            return;
        }

        switch (node)
        {
            case HtmlNode html:
                // 信任边界：与方法注释里说的一致，内容由脚本作者提供，不转义。
                builder.Append(html.Html);
                return;
            case ScalarNode scalar:
                RenderScalar(scalar, builder);
                return;
            case ListNode list:
                RenderList(list, options, builder, depth);
                return;
            case ObjectNode { Kind: ObjectNodeKind.Exception } exception:
                RenderException(exception, options, builder, depth);
                return;
            case ObjectNode obj:
                RenderObject(obj, options, builder, depth);
                return;
        }
    }

    private static void RenderScalar(ScalarNode scalar, StringBuilder builder)
    {
        if (scalar.IsNull)
        {
            builder.Append("<span class=\"lp-null\">null</span>");
            return;
        }

        // 深度上限切在这里：容器没有展开，只剩一个占位。把类型名（List`1[System.Object]）
        // 当内容打出来，用户会以为那是一段数据；提示放进 title，鼠标悬停才展开原因。
        if (scalar.IsTruncated)
        {
            builder.Append("<span class=\"lp-truncated\" title=\"")
                .Append(WebUtility.HtmlEncode(scalar.TruncationNote ?? "已截断"))
                .Append("\">…</span>");
            return;
        }

        var text = WebUtility.HtmlEncode(scalar.Text);
        var value = scalar.Value;
        var css = value switch
        {
            string or char or DateTime or DateTimeOffset or TimeSpan or Guid or Uri => "lp-string",
            bool => "lp-number",
            _ when value is not null && (value.GetType().IsPrimitive || value is decimal) => "lp-number",
            _ => string.Empty,
        };

        if (css.Length == 0)
        {
            builder.Append(text);
        }
        else
        {
            builder.Append("<span class=\"").Append(css).Append("\">").Append(text).Append("</span>");
        }

        if (scalar.IsCircular)
        {
            builder.Append("<span class=\"lp-note\"> (循环引用)</span>");
        }
    }

    private static void RenderList(ListNode list, FormatOptions options, StringBuilder builder, int depth)
    {
        var items = list.Items;
        if (items.Count == 0)
        {
            builder.Append("<span class=\"lp-type\">").Append(WebUtility.HtmlEncode(list.TypeName)).Append(" (empty)</span>");
            return;
        }

        var columns = TryGetColumns(items);
        if (columns is not null)
        {
            builder.Append("<table class=\"lp-table\"");
            AppendNameAttribute(list, builder);
            builder.Append('>');
            builder.Append("<tr><th>#</th>");
            foreach (var column in columns)
            {
                builder.Append("<th>").Append(WebUtility.HtmlEncode(column)).Append("</th>");
            }

            builder.Append("</tr>");
            for (var i = 0; i < items.Count; i++)
            {
                builder.Append("<tr><td class=\"lp-type\">").Append(i + 1).Append("</td>");
                var obj = (ObjectNode)items[i];
                foreach (var column in columns)
                {
                    builder.Append("<td>");
                    var member = obj.Members.FirstOrDefault(m => m.MemberName == column);
                    if (member is null)
                    {
                        builder.Append("<span class=\"lp-null\">-</span>");
                    }
                    else
                    {
                        Render(member, options, builder, depth + 1);
                    }

                    builder.Append("</td>");
                }

                builder.Append("</tr>");
            }

            builder.Append("</table>");
        }
        else
        {
            builder.Append("<table class=\"lp-table\"");
            AppendNameAttribute(list, builder);
            builder.Append("><tr><th>#</th><th>Value</th></tr>");
            for (var i = 0; i < items.Count; i++)
            {
                builder.Append("<tr><td class=\"lp-type\">").Append(i + 1).Append("</td><td>");
                Render(items[i], options, builder, depth + 1);
                builder.Append("</td></tr>");
            }

            builder.Append("</table>");
        }

        AppendCountNote(list, builder);
    }

    private static void RenderObject(ObjectNode obj, FormatOptions options, StringBuilder builder, int depth)
    {
        if (obj.Members.Count == 0)
        {
            builder.Append("<span class=\"lp-type\">").Append(WebUtility.HtmlEncode(obj.TypeName)).Append("</span>");
            return;
        }

        // 顶层匿名对象（new { A = 1, B = 2 }.Dump()）按横表渲染：成员名就是表头。
        // 竖表的表头只能是该对象的类型名，而匿名类型的 CLR 名字是 <>f__AnonymousType0`2，
        // 印出来等于给人看乱码 —— 和嵌套表头上一轮改掉的是同一个问题，只是顶层没成员名可退。
        // 「结果转数据网格」开关同样走这条路：任何顶层对象都按成员名铺成一行横表。
        if (obj.MemberName is null && (options.ToGrid || IsAnonymousTypeName(obj.TypeName)))
        {
            RenderAnonymousObjectRow(obj, options, builder, depth);
            return;
        }

        // 表头写「这块值叫什么」：嵌套成员用成员名（客户），顶层节点没有成员名才用类型名。
        // 匿名类型的 CLR 名字是 <>f__AnonymousType1`3，直接印在表格头上等于给人看乱码。
        var caption = obj.MemberName ?? obj.TypeName ?? "Object";
        builder.Append("<table class=\"lp-table\"");
        AppendNameAttribute(obj, builder);
        builder.Append('>');
        builder.Append("<tr><th>").Append(WebUtility.HtmlEncode(caption)).Append("</th><th>Value</th></tr>");
        foreach (var member in obj.Members)
        {
            builder.Append("<tr><td class=\"lp-key\">")
                .Append(WebUtility.HtmlEncode(member.MemberName ?? string.Empty))
                .Append("</td><td>");
            Render(member, options, builder, depth + 1);
            builder.Append("</td></tr>");
        }

        builder.Append("</table>");
        AppendCountNote(obj, builder);
    }
}
