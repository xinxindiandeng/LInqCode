using System.Globalization;
using System.Text;

namespace Lp.Arc.Services.Results;

/// <summary>
/// 把结果表格写成文本：制表符（贴回电子表格）与 RFC 4180 CSV（导出文件）。
/// </summary>
/// <remarks>
/// 两种格式各有一套转义规则，但「取值 → 转义 → 拼行」的骨架是同一份：
/// <list type="bullet">
/// <item>TSV 把单元格里的 <c>\t</c>/<c>\r</c>/<c>\n</c> 换成空格——留着会把一列拆成两列；</item>
/// <item>CSV 用引号包裹并复制引号——那是 RFC 4180 的唯一正确写法。</item>
/// </list>
/// 放在服务层而不是界面里：复制与导出必须是同一条取值路径，否则「复制出来的」和「导出的」会对不上。
/// </remarks>
internal static class GridText
{
    /// <summary>复制用：制表符分隔，列对齐由电子表格自己处理。</summary>
    public static string ToTsv(
        GridResult grid,
        IReadOnlyList<GridRow> rows,
        bool includeHeaders = true)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rows);

        var builder = new StringBuilder();
        if (includeHeaders)
        {
            for (var index = 0; index < grid.Columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                AppendSanitized(builder, grid.Columns[index].Header);
            }

            builder.AppendLine();
        }

        foreach (var row in rows)
        {
            for (var index = 0; index < grid.Columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                AppendSanitized(builder, CellText(row, index));
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>导出用：CSV，逗号分隔，含引号转义（单元格里的换行保留在引号内）。</summary>
    public static string ToCsv(
        GridResult grid,
        IReadOnlyList<GridRow> rows,
        bool includeHeaders = true)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rows);

        var builder = new StringBuilder();
        if (includeHeaders)
        {
            for (var index = 0; index < grid.Columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                AppendCsvField(builder, grid.Columns[index].Header);
            }

            builder.AppendLine();
        }

        foreach (var row in rows)
        {
            for (var index = 0; index < grid.Columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                AppendCsvField(builder, CellText(row, index));
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>取单元格文字；行比列短时按空串处理（截断的结果常有这种行）。</summary>
    public static string CellText(GridRow row, int index) =>
        index < row.Cells.Count ? row.Cells[index].Text : string.Empty;

    private static void AppendSanitized(StringBuilder builder, string value)
    {
        if (value.AsSpan().IndexOfAny('\t', '\r', '\n') < 0)
        {
            builder.Append(value);
            return;
        }

        foreach (var character in value)
        {
            builder.Append(character is '\t' or '\r' or '\n' ? ' ' : character);
        }
    }

    private static void AppendCsvField(StringBuilder builder, string value)
    {
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            builder.Append(value);
            return;
        }

        builder.Append('"');
        foreach (var character in value)
        {
            if (character == '"')
            {
                builder.Append('"');
            }

            builder.Append(character);
        }

        builder.Append('"');
    }

    /// <summary>行数文案统一在这里拼，界面与冒烟报告看到的数字才一致。</summary>
    public static string RowsText(int visible, int total) =>
        visible == total
            ? string.Create(CultureInfo.InvariantCulture, $"{visible} 行")
            : string.Create(CultureInfo.InvariantCulture, $"{visible} / {total} 行");
}
