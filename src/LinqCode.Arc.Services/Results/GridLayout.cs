using System.Globalization;
using System.Text;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 表格布局：把「表头 + 行文本」变成带列宽的结果块。
/// </summary>
/// <remarks>
/// 两条来路共用这一份实现：SQL 结果块自带 <c>GridPayload</c>，C# 的 <c>Dump</c> 走 HTML 解析。
/// 列宽算法只写一次，两个来源的表格看起来才会一致。
/// </remarks>
internal static class GridLayout
{
    /// <summary>单元格最小/最大宽度：太窄看不清，太宽会把横向滚动条顶出来。</summary>
    private const double MinColumnWidth = 48;
    private const double MaxColumnWidth = 280;

    public static GridResult Build(
        string title,
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string?>> rows,
        int? totalRows = null,
        bool hasMore = false)
    {
        var widths = ComputeWidths(headers, rows);
        var columns = headers
            .Select((header, index) => new GridColumn(header, widths[index]))
            .ToArray();
        var gridRows = rows
            .Select(cells => new GridRow(
                cells.Select((text, index) => new GridCell(
                          text,
                          index < widths.Length ? widths[index] : MaxColumnWidth))
                     .ToArray()))
            .ToArray();

        return new GridResult(title, columns, gridRows, totalRows, hasMore);
    }

    /// <summary>列宽按「这一列最长的那条」估算：中日韩字符算两个西文宽度。</summary>
    private static double[] ComputeWidths(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows)
    {
        var widths = new double[headers.Count];
        for (var index = 0; index < headers.Count; index++)
        {
            var longest = DisplayWidth(headers[index]);
            foreach (var row in rows)
            {
                if (index < row.Count)
                {
                    longest = Math.Max(longest, DisplayWidth(row[index] ?? "null"));
                }
            }

            widths[index] = Math.Clamp(20 + (longest * 7.6), MinColumnWidth, MaxColumnWidth);
        }

        return widths;
    }

    /// <summary>
    /// 按 Unicode 标量算列宽：UTF-16 代理对只算一个字符，组合记号/零宽格式字符不占位。
    /// </summary>
    private static int DisplayWidth(string text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.EnclosingMark
                or UnicodeCategory.Format
                or UnicodeCategory.Control)
            {
                continue;
            }

            width += rune.Value >= 0x2E80 ? 2 : 1;
        }

        return width;
    }
}
