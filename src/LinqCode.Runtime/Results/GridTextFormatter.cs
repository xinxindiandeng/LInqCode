using System.Globalization;
using System.Net;
using System.Text;

namespace LinqCode.Runtime.Results;

/// <summary>
/// 表格载荷的文本/HTML 副本与单元格文本化。
/// </summary>
/// <remarks>
/// SQL 结果集与 <c>DataTable</c>/<c>DbDataReader</c> 的 Dump 是同一件事（行列数据铺成网格），
/// 两份副本必须同一套口径：同一张表在 SQL 页签与 Dump 结果里长成两种样子只是白添一套规则。
/// </remarks>
internal static class GridTextFormatter
{
    public static string BuildText(
        IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyList<string?>> rows,
        bool truncated)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join('\t', columns.Select(Sanitize)));
        foreach (var row in rows)
        {
            builder.AppendLine(string.Join('\t', row.Select(cell => Sanitize(cell ?? string.Empty))));
        }

        if (truncated)
        {
            builder.AppendLine("(truncated)");
        }

        return builder.ToString();
    }

    public static string BuildHtml(
        IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyList<string?>> rows,
        bool truncated)
    {
        var builder = new StringBuilder();
        builder.Append("<table class=\"lp-table\"><thead><tr>");
        foreach (var column in columns)
        {
            builder.Append("<th>").Append(WebUtility.HtmlEncode(column)).Append("</th>");
        }

        builder.Append("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            builder.Append("<tr>");
            foreach (var cell in row)
            {
                // 空值与两个 GUI（Arc GridCell.Text / WPF GridView）同一写法：表格里写 null，
                // 数据出口（TSV/CSV）才写空单元格。
                builder.Append("<td>").Append(WebUtility.HtmlEncode(cell ?? "null")).Append("</td>");
            }

            builder.Append("</tr>");
        }

        builder.Append("</tbody></table>");
        if (truncated)
        {
            builder.Append("<div class=\"lp-note\">(truncated)</div>");
        }

        return builder.ToString();
    }

    /// <summary>单元格一律转成 invariant 字符串：表格要跨进程传，日期/数字不能带本机文化。</summary>
    public static string? FormatCell(object? value) => value switch
    {
        null => null,
        string text => text,
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        byte[] bytes => "0x" + Convert.ToHexString(bytes),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static string Sanitize(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
