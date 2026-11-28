using System.Net;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

/// <summary>把 ObjectNode 渲染为自包含 HTML。所有文本都经过转义，不执行用户脚本。</summary>
public sealed class HtmlResultsFormatter : IResultsFormatter
{
    public string Format(ObjectNode node, FormatOptions options)
    {
        ArgumentNullException.ThrowIfNull(node);
        var builder = new StringBuilder(256);
        builder.Append("<div class=\"lp-dump\">");
        Render(node, options, builder, depth: 0);
        builder.Append("</div>");
        return builder.ToString();
    }

    public static string Style(FormatOptions options)
    {
        var dark = options.IsDarkTheme;
        var bg = dark ? "#1e1e1e" : "#ffffff";
        var fg = dark ? "#d4d4d4" : "#1f1f1f";
        var border = dark ? "#3f3f46" : "#e0e0e0";
        var header = dark ? "#2d2d30" : "#f3f3f3";
        var accent = dark ? "#4ec9b0" : "#0f7b6c";
        var stringColor = dark ? "#ce9178" : "#a31515";
        var numberColor = dark ? "#b5cea8" : "#098658";
        var keywordColor = dark ? "#569cd6" : "#0000ff";
        var errorBg = dark ? "#442726" : "#fde7e9";

        return $$"""
            html, body { margin: 0; padding: 0; background: {{bg}}; color: {{fg}};
              font-family: "Segoe UI", "Microsoft YaHei UI", sans-serif; font-size: 13px; }
            .linqcode-results { padding: 12px 16px; }
            .lp-dump { margin: 0 0 14px 0; }
            .lp-title { font-weight: 600; color: {{accent}}; margin: 4px 0 6px 0; }
            table.lp-table { border-collapse: collapse; margin: 2px 0 8px 0; min-width: 180px; }
            table.lp-table th { background: {{header}}; text-align: left; font-weight: 600;
              border: 1px solid {{border}}; padding: 4px 10px; position: sticky; top: 0; }
            table.lp-table td { border: 1px solid {{border}}; padding: 3px 10px; vertical-align: top; }
            table.lp-table tr:nth-child(even) td { background: {{(dark ? "#252526" : "#fafafa")}}; }
            .lp-key { color: {{accent}}; padding-right: 8px; white-space: nowrap; }
            .lp-string { color: {{stringColor}}; }
            .lp-number { color: {{numberColor}}; }
            .lp-null { color: #808080; font-style: italic; }
            .lp-type { color: {{(dark ? "#808080" : "#6f6f6f")}}; font-size: 11px; }
            .lp-note { color: {{(dark ? "#c586c0" : "#af00db")}}; font-size: 11px; }
            .lp-exception { background: {{errorBg}}; border-left: 3px solid #f14c4c; padding: 8px 12px; }
            .lp-exception .lp-ex-type { color: #f14c4c; font-weight: 600; }
            .lp-exception pre { white-space: pre-wrap; margin: 6px 0 0 0; font-family: Consolas, monospace; font-size: 12px; }
            .lp-inline { display: inline; margin: 0; }
            .lp-collapsed { color: {{(dark ? "#9d9d9d" : "#6f6f6f")}}; font-style: italic;
              border-bottom: 1px dotted currentColor; }
            """;
    }

    private static void Render(ObjectNode node, FormatOptions options, StringBuilder builder, int depth)
    {
        if (depth > options.MaxDepth)
        {
            builder.Append("<span class=\"lp-note\">[…]</span>");
            return;
        }

        switch (node)
        {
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
    private static bool IsAnonymousTypeName(string? typeName) =>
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

    private static string[]? TryGetColumns(IReadOnlyList<ObjectNode> items)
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
