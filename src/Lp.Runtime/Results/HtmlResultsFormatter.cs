using System.Net;
using System.Text;
using Lp.Abstractions.Results;
using Lp.Core.Results;

namespace Lp.Runtime.Results;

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
            .lp-results { padding: 12px 16px; }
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
            builder.Append("<table class=\"lp-table\">");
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
            builder.Append("<table class=\"lp-table\"><tr><th>#</th><th>Value</th></tr>");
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

        builder.Append("<table class=\"lp-table\">");
        builder.Append("<tr><th>").Append(WebUtility.HtmlEncode(obj.TypeName ?? "Object")).Append("</th><th>Value</th></tr>");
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
                if (member is ScalarNode && member.MemberName is { } name && !columns.Contains(name))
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
}
