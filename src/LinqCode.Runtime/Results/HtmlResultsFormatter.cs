using System.Net;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

/// <summary>把 ObjectNode 渲染为自包含 HTML。所有文本都经过转义，不执行用户脚本。</summary>
public sealed partial class HtmlResultsFormatter : IResultsFormatter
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
}
