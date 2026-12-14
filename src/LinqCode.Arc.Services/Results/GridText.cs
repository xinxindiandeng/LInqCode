using System.Globalization;
using System.Text;
using SharedCsv = LinqCode.Abstractions.Results.Csv;

namespace LinqCode.Arc.Services.Results;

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

                SharedCsv.AppendTsvField(builder, grid.Columns[index].Header);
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

                SharedCsv.AppendTsvField(builder, CellValue(row, index));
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

                SharedCsv.AppendField(builder, grid.Columns[index].Header);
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

                SharedCsv.AppendField(builder, CellValue(row, index));
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>取单元格的显示文字；行比列短时按空串处理（截断的结果常有这种行）。</summary>
    public static string CellText(GridRow row, int index) =>
        index < row.Cells.Count ? row.Cells[index].Text : string.Empty;

    /// <summary>取单元格的原始值（<c>null</c> 表示没有数据）。复制与导出只能用这个：把显示用的 <c>null</c> 写进 CSV 等于造假数据。</summary>
    public static string? CellValue(GridRow row, int index) =>
        index < row.Cells.Count ? row.Cells[index].Value : null;

    /// <summary>行数文案统一在这里拼，界面与冒烟报告看到的数字才一致。</summary>
    /// <remarks>
    /// <paramref name="hasMore"/> 为真时总数后面跟 <c>+</c>：源结果被上限截断，
    /// 只报 <c>10000 行</c> 会让用户以为表就这么长。
    /// </remarks>
    public static string RowsText(int visible, int total, bool hasMore = false)
    {
        var suffix = hasMore ? "+" : string.Empty;
        return visible == total
            ? string.Create(CultureInfo.InvariantCulture, $"{visible}{suffix} 行")
            : string.Create(CultureInfo.InvariantCulture, $"{visible} / {total}{suffix} 行");
    }
}
