using System.Collections;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Results;

namespace LinqCode.UI.Grid;

public sealed partial class GridDataSource : IGridSource
{
    // 导出：复制（TSV）与 CSV 共用同一套转义规则（AppendSanitized）。
    /// <summary>生成制表符分隔文本。单元格内的换行/制表符替换为空格，保证列对齐。</summary>
    public string CopyRows(IEnumerable<object?> rows, bool includeHeaders = true)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var columns = Columns;
        var builder = new System.Text.StringBuilder();

        if (includeHeaders)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                AppendSanitized(builder, columns[index].Name);
            }

            builder.AppendLine();
        }

        foreach (var item in rows)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                AppendSanitized(builder, FormatValue(GetValue(item, columns[index].Name)));
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>生成 RFC 4180 CSV；值与日期保持 InvariantCulture，避免区域设置影响导出。</summary>
    public string ToCsv(IEnumerable<object?> rows, bool includeHeaders = true)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var columns = Columns;
        var builder = new System.Text.StringBuilder();

        if (includeHeaders)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                Csv.AppendField(builder, columns[index].Name);
            }

            builder.AppendLine();
        }

        foreach (var item in rows)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                Csv.AppendField(builder, FormatValue(GetValue(item, columns[index].Name)));
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    public async Task<string> CopyRangeAsync(
        int offset,
        int count,
        bool includeHeaders = true,
        CancellationToken cancellationToken = default)
    {
        var page = await LoadPageAsync(offset, count, cancellationToken).ConfigureAwait(false);
        return CopyRows(page.Items, includeHeaders);
    }

    private static void AppendSanitized(System.Text.StringBuilder builder, string value)
    {
        if (value.AsSpan().IndexOfAny('\t', '\r', '\n') < 0)
        {
            builder.Append(value);
            return;
        }

        foreach (var ch in value)
        {
            builder.Append(ch is '\t' or '\r' or '\n' ? ' ' : ch);
        }
    }
}
