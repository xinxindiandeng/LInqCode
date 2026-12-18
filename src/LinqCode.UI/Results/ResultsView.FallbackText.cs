using System.Globalization;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.Core.Text;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>整批结果压成纯文本：剪贴板兜底与 WebView2 降级面板共用。</summary>
    internal static string BuildFallbackText(IReadOnlyList<ResultChunk> chunks)
    {
        var builder = new StringBuilder();
        foreach (var chunk in chunks)
        {
            var line = FallbackLineOf(chunk);
            var remaining = FallbackTextLimit - builder.Length;
            if (remaining <= 0)
            {
                builder.AppendLine(LocalizationHub.Current?["Results.OutputTruncated"] ?? "[输出过多，已截断]");
                break;
            }

            if (line.Length > remaining)
            {
                builder.Append(line.AsSpan(0, remaining)).AppendLine("…");
                break;
            }

            builder.AppendLine(line);
        }

        return builder.ToString();
    }

    /// <summary>
    /// 单块的可读文本：纯文本块直接用 Text；网格、图表与图片按各自的结构化载荷兜底，
    /// 否则图形界面关掉纯文本生成后，复制与降级面板会只剩空行。
    /// </summary>
    private static string FallbackLineOf(ResultChunk chunk)
    {
        if (!string.IsNullOrEmpty(chunk.Text))
        {
            return chunk.Text;
        }

        if (chunk.Grid is { } grid)
        {
            return GridText(grid);
        }

        if (chunk.Chart is { } chart)
        {
            return ChartText(chunk.Title, chart);
        }

        // 【为什么 HTML 也要抽文本】WPF 结果区默认把对象图渲染成 HTML（没有 Text 字段），
        // 只在 WebView2 里才看得见。浏览器进程一崩，降级文本就是空字符串 ——
        // 用户看到的结果区一片空白，而这恰恰发生在「最需要看到结果」的时候。
        if (chunk.Html is { Length: > 0 } html)
        {
            var plain = ToPlainText(html);
            if (plain.Length > 0)
            {
                return plain;
            }
        }

        return chunk.Error?.Message ?? string.Empty;
    }

    private static string GridText(GridPayload grid)
    {
        var builder = new StringBuilder();
        var columns = grid.Columns;
        for (var index = 0; index < columns.Count; index++)
        {
            if (index > 0)
            {
                builder.Append('\t');
            }

            Csv.AppendTsvField(builder, columns[index]);
        }

        foreach (var row in grid.Rows)
        {
            builder.AppendLine();
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                Csv.AppendTsvField(builder, index < row.Count ? row[index] : null);
            }
        }

        return builder.ToString();
    }

    private static string ChartText(string? chunkTitle, ChartSpec chart)
    {
        var label = LocalizationHub.Current?["Results.Chart"] ?? "图表";
        var title = !string.IsNullOrWhiteSpace(chunkTitle) ? chunkTitle : chart.Title;
        var name = string.IsNullOrWhiteSpace(title) ? chart.Kind.ToString() : title;
        return string.Create(CultureInfo.InvariantCulture, $"[{label}] {name}");
    }

    /// <summary>把自产的结果 HTML 压成可读文本（降级展示用，不求版式只求内容）。</summary>
    /// <remarks>
    /// 实现在 <see cref="HtmlToText.Convert"/>：终端输出与剪贴板兜底用的是同一份，
    /// 同一段结果不能因为「在哪看」而长成两种样子。
    /// </remarks>
    internal static string ToPlainText(string html) => HtmlToText.Convert(html);
}
