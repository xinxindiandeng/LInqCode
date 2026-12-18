using System.Net;
using System.Text;
using LinqCode.Arc.Localization;
using LinqCode.Core.Charts;
using SharedCsv = LinqCode.Abstractions.Results.Csv;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 把结果块拼成一份能独立打开的 HTML 文档（「导出结果 HTML」与「复制为富文本」共用）。
/// </summary>
/// <remarks>
/// 为什么不在本端再加一个 HTML 渲染器：Arc 的结果区是原生控件，手上只有块模型；
/// 导出要的是一份「离线也能看」的静态文档，所以这里只做最朴素的排版 ——
/// 表格、等宽文本、错误块、内联 SVG。它<b>不需要</b>和屏幕像素级一致，
/// 但行、列、图必须齐全，否则导出物会丢数据。
/// </remarks>
public static class ResultsHtml
{
    /// <summary>按当前主题生成整页 HTML（<c>&lt;!DOCTYPE html&gt;</c> 起，可直接落盘）。</summary>
    public static string BuildDocument(IReadOnlyList<DocumentResult> results, bool dark = false)
    {
        var bg = dark ? "#1e1e1e" : "#ffffff";
        var fg = dark ? "#d4d4d4" : "#1f1f1f";
        var border = dark ? "#3f3f46" : "#e3e3e3";
        var header = dark ? "#2d2d30" : "#f3f3f3";
        var alt = dark ? "#252526" : "#f7f7f7";
        var accent = dark ? "#4ec9b0" : "#0b6dbd";
        var muted = dark ? "#808080" : "#6e6e6e";
        var errorBg = dark ? "#442726" : "#fde7e9";
        var error = dark ? "#f14c4c" : "#c42b1c";

        var builder = new StringBuilder(4096);
        builder.Append($$"""
            <!DOCTYPE html><html data-theme="{{(dark ? "dark" : "light")}}"><head><meta charset="utf-8" />
            <title>Results</title>
            <style>
            html,body{margin:0;padding:0;background:{{bg}};color:{{fg}};
              font-family:"Segoe UI","Microsoft YaHei UI",sans-serif;font-size:13px;}
            .linqcode-results{padding:12px 16px;}
            .lp-title{font-weight:600;color:{{accent}};margin:8px 0 6px 0;}
            table.lp-table{border-collapse:collapse;margin:2px 0 8px 0;min-width:180px;}
            table.lp-table th{background:{{header}};text-align:left;font-weight:600;
              border:1px solid {{border}};padding:4px 10px;}
            table.lp-table td{border:1px solid {{border}};padding:3px 10px;vertical-align:top;}
            table.lp-table tr:nth-child(even) td{background:{{alt}};}
            pre.lp-console{white-space:pre-wrap;margin:0 0 10px 0;font-family:Consolas,monospace;font-size:12px;}
            .lp-exception{background:{{errorBg}};border-left:3px solid {{error}};padding:8px 12px;margin:0 0 12px 0;}
            .lp-exception .lp-ex-type{color:{{error}};font-weight:600;}
            .lp-exception pre{white-space:pre-wrap;margin:6px 0 0 0;font-family:Consolas,monospace;font-size:12px;}
            .lp-diag{color:{{error}};margin:0 0 8px 0;font-family:Consolas,monospace;font-size:12px;}
            .lp-chart{margin:0 0 14px 0;max-width:760px;}
            .lp-chart svg{display:block;max-width:100%;height:auto;}
            .lp-image{margin:0 0 14px 0;max-width:760px;}
            .lp-image img{display:block;max-width:100%;height:auto;}
            .lp-image figcaption{color:{{muted}};margin:4px 0;}
            .lp-muted{color:{{muted}};}
            </style></head><body><div class="linqcode-results">
            """);

        foreach (var result in results)
        {
            AppendBlock(builder, result, dark);
        }

        builder.Append("</div></body></html>");
        return builder.ToString();
    }

    /// <summary>剪贴板的纯文本兜底：没有富文本接收方（记事本、终端）时至少不丢内容。</summary>
    public static string BuildPlainText(IReadOnlyList<DocumentResult> results)
    {
        var builder = new StringBuilder();
        foreach (var result in results)
        {
            switch (result)
            {
                case TextResult text:
                    builder.AppendLine(text.Text);
                    break;

                case ErrorResult error:
                    builder.AppendLine($"{error.Title}: {error.Message}");
                    break;

                case DiagnosticResult diagnostic:
                    builder.AppendLine($"{diagnostic.Code} {diagnostic.Location}: {diagnostic.Message}");
                    break;

                case GridResult grid:
                    AppendGridPlainText(builder, grid);
                    break;

                case ChartResult chart:
                    builder.AppendLine($"[{Loc("Results.Chart", "图表")}] {chart.Spec.Title ?? string.Empty}".Trim());
                    break;

                case ImageResult image:
                    builder.AppendLine($"[{Loc("Results.Image", "图片")}] {image.Title}".Trim());
                    break;
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>表格的纯文本形态与复制/导出同一套 TSV 转义：单元格里的制表符/换行不能把列拆开。</summary>
    private static void AppendGridPlainText(StringBuilder builder, GridResult grid)
    {
        for (var index = 0; index < grid.Columns.Count; index++)
        {
            if (index > 0)
            {
                builder.Append('\t');
            }

            SharedCsv.AppendTsvField(builder, grid.Columns[index].Header);
        }

        builder.AppendLine();
        foreach (var row in grid.Rows)
        {
            for (var index = 0; index < grid.Columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                SharedCsv.AppendTsvField(builder, index < row.Cells.Count ? row.Cells[index].Text : string.Empty);
            }

            builder.AppendLine();
        }
    }

    private static void AppendBlock(StringBuilder builder, DocumentResult result, bool dark)
    {
        switch (result)
        {
            case TextResult text:
                builder.Append("<pre class=\"lp-console\">")
                    .Append(WebUtility.HtmlEncode(text.Text))
                    .Append("</pre>");
                break;

            case ErrorResult error:
                builder.Append("<div class=\"lp-exception\"><div class=\"lp-ex-type\">")
                    .Append(WebUtility.HtmlEncode(error.Title))
                    .Append("</div><pre>")
                    .Append(WebUtility.HtmlEncode(error.Message))
                    .Append("</pre></div>");
                break;

            case DiagnosticResult diagnostic:
                builder.Append("<div class=\"lp-diag\">")
                    .Append(WebUtility.HtmlEncode($"{diagnostic.Code} {diagnostic.Location} {diagnostic.Message}"))
                    .Append("</div>");
                break;

            case GridResult grid:
                AppendTitle(builder, grid.Title);
                builder.Append("<table class=\"lp-table\"><thead><tr>");
                foreach (var column in grid.Columns)
                {
                    builder.Append("<th>").Append(WebUtility.HtmlEncode(column.Header)).Append("</th>");
                }

                builder.Append("</tr></thead><tbody>");
                foreach (var row in grid.Rows)
                {
                    builder.Append("<tr>");
                    foreach (var cell in row.Cells)
                    {
                        builder.Append("<td>").Append(WebUtility.HtmlEncode(cell.Text)).Append("</td>");
                    }

                    builder.Append("</tr>");
                }

                builder.Append("</tbody></table>");
                builder.Append("<div class=\"lp-muted\">")
                    .Append(WebUtility.HtmlEncode(grid.RowCountText))
                    .Append("</div>");
                break;

            case ChartResult chart:
                AppendTitle(builder, chart.ShowBlockTitle ? chart.Title : null);
                builder.Append("<div class=\"lp-chart\">")
                    .Append(InlineSvg(chart.Spec, dark))
                    .Append("</div>");
                break;

            case ImageResult image:
                AppendImage(builder, image);
                break;
        }
    }

    private static void AppendImage(StringBuilder builder, ImageResult image)
    {
        var title = string.IsNullOrWhiteSpace(image.Title) ? Loc("Results.Image", "图片") : image.Title;
        var mime = string.IsNullOrWhiteSpace(image.Mime) ? "image/png" : image.Mime;
        builder.Append("<figure class=\"lp-image\"><img alt=\"")
            .Append(WebUtility.HtmlEncode(title))
            .Append("\" src=\"data:")
            .Append(WebUtility.HtmlEncode(mime))
            .Append(";base64,")
            .Append(Convert.ToBase64String(image.Data))
            .Append("\" /><figcaption>")
            .Append(WebUtility.HtmlEncode(title))
            .Append("</figcaption></figure>");
    }

    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    private static void AppendTitle(StringBuilder builder, string? title)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            builder.Append("<div class=\"lp-title\">")
                .Append(WebUtility.HtmlEncode(title))
                .Append("</div>");
        }
    }

    /// <summary>
    /// 图表复用内核导出文档，再剥掉 XML 声明：HTML 里内联 SVG 不能带 <c>&lt;?xml ...?&gt;</c>。
    /// </summary>
    private static string InlineSvg(ChartSpec spec, bool dark)
    {
        var document = ChartExport.BuildSvgDocument(spec, dark);
        var declarationEnd = document.IndexOf("?>\n", StringComparison.Ordinal);
        return declarationEnd >= 0 ? document[(declarationEnd + 3)..] : document;
    }
}
