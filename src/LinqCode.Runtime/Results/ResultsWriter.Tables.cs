using System.Data;
using System.Data.Common;
using System.Globalization;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

// 结果块的「表格化」一侧：行列数据源铺成网格、网格载荷的结构化版本、
// 以及组合输出（HorizontalRun/VerticalRun）要用的单值格式化。
// 与主文件的切分依据是「谁依赖 System.Data」：主文件只管追加/限流/编号，不碰行列数据。
public sealed partial class ResultsWriter
{
    /// <summary>
    /// 把 <see cref="DataTable"/> / <see cref="DataView"/> / <see cref="DbDataReader"/> 铺成数据网格块。
    /// </summary>
    /// <remarks>
    /// 行列表数据源与 SQL 直跑的结果集是同一件事，共用 <see cref="GridPayload"/> 加文本/HTML 副本。
    /// DataReader 只读第一个结果集并停在 <see cref="FormatOptions.MaxRows"/>：多结果集请用 SQL 语言模式。
    /// </remarks>
    private bool TryWriteTable(object value, string? title, int? sourceLine, string? slot)
    {
        var maxRows = FormatOptions.MaxRows;
        IReadOnlyList<string> columns;
        var rows = new List<IReadOnlyList<string?>>();
        var truncated = false;

        switch (value)
        {
            case DataTable table:
                columns = table.Columns.Cast<DataColumn>().Select(static column => column.ColumnName).ToArray();
                foreach (DataRow row in table.Rows)
                {
                    if (rows.Count >= maxRows)
                    {
                        truncated = true;
                        break;
                    }

                    rows.Add(ReadRow(row.ItemArray));
                }

                break;

            // DataView.Table 在可空注解里允许为 null（脱离 DataTable 的 DataView 实际不存在）。
            case DataView view when view.Table is { } viewTable:
                columns = viewTable.Columns.Cast<DataColumn>().Select(static column => column.ColumnName).ToArray();
                foreach (DataRowView row in view)
                {
                    if (rows.Count >= maxRows)
                    {
                        truncated = true;
                        break;
                    }

                    rows.Add(ReadRow(row.Row.ItemArray));
                }

                break;

            case DbDataReader reader:
                // 只影响行数的语句（INSERT/UPDATE）没有列：与 SQL 直跑一样给一句受影响行数。
                if (reader.FieldCount == 0)
                {
                    WriteText(
                        string.Create(CultureInfo.InvariantCulture, $"{reader.RecordsAffected} row(s) affected."),
                        title,
                        sourceLine,
                        slot);
                    return true;
                }

                columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
                while (reader.Read())
                {
                    if (rows.Count >= maxRows)
                    {
                        truncated = true;
                        break;
                    }

                    var cells = new string?[reader.FieldCount];
                    for (var index = 0; index < cells.Length; index++)
                    {
                        cells[index] = reader.IsDBNull(index)
                            ? null
                            : GridTextFormatter.FormatCell(reader.GetValue(index));
                    }

                    rows.Add(cells);
                }

                break;

            default:
                return false;
        }

        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            ResultPayloadKind.Grid,
            title,
            FormatOptions.EmitPlainText ? GridTextFormatter.BuildText(columns, rows, truncated) : null,
            FormatOptions.EmitGridHtml ? GridTextFormatter.BuildHtml(columns, rows, truncated) : null,
            null,
            DateTimeOffset.Now,
            new GridPayload(columns, rows, truncated ? null : rows.Count),
            SourceLine: sourceLine,
            Slot: slot));
        return true;
    }

    private static string?[] ReadRow(object?[] values)
    {
        var cells = new string?[values.Length];
        for (var index = 0; index < cells.Length; index++)
        {
            cells[index] = values[index] is null or DBNull
                ? null
                : GridTextFormatter.FormatCell(values[index]);
        }

        return cells;
    }

    /// <summary>
    /// 横表（<c>Dump(toGrid: true)</c> 或顶层匿名对象）与 <c>Dump(toGrid: true)</c> 序列的结构化版本。
    /// </summary>
    /// <remarks>
    /// 判定必须与 <see cref="HtmlResultsFormatter"/> 的表格分支一致（同一份 HTML，两种出口）：
    /// 顶层对象铺成一行横表；<c>toGrid</c> 下的顶层序列铺成多行表，列名复用 HTML 那边的同构列判定。
    /// </remarks>
    private GridPayload? BuildGrid(ObjectNode node, FormatOptions options)
    {
        if (node is ListNode { MemberName: null } list)
        {
            // 空序列在 HTML 里只是一句 "(empty)" 提示，没有表格可搬。
            return options.ToGrid && list.Items.Count > 0 ? BuildListGrid(list, options) : null;
        }

        if (node is not ObjectNode { Kind: ObjectNodeKind.Object, MemberName: null } obj
            || obj.Members.Count == 0)
        {
            return null;
        }

        // 与 HtmlResultsFormatter.RenderObject 的判定同源：显式/全局网格开关，或匿名类型。
        if (!options.ToGrid && !HtmlResultsFormatter.IsAnonymousTypeName(obj.TypeName))
        {
            return null;
        }

        var columns = new string[obj.Members.Count];
        var cells = new string?[obj.Members.Count];
        for (var index = 0; index < obj.Members.Count; index++)
        {
            var member = obj.Members[index];
            columns[index] = member.MemberName ?? string.Empty;
            cells[index] = GridCell(member, options);
        }

        return new GridPayload(columns, new[] { (IReadOnlyList<string?>)cells }, 1);
    }

    /// <summary>序列铺成多行表：列名与 HTML 表格同源；不能铺成表时退成一列 <c>Value</c>。</summary>
    private GridPayload BuildListGrid(ListNode list, FormatOptions options)
    {
        var columns = HtmlResultsFormatter.TryGetColumns(list.Items);
        var rows = new List<IReadOnlyList<string?>>();
        var truncated = false;
        foreach (var item in list.Items)
        {
            if (rows.Count >= options.MaxRows)
            {
                truncated = true;
                break;
            }

            if (columns is null)
            {
                rows.Add(new[] { GridCell(item, options) });
                continue;
            }

            var cells = new string?[columns.Length];
            for (var index = 0; index < columns.Length; index++)
            {
                // 缺列照 HTML 的规则留空格子（HTML 是 "-"），不拿占位符冒充数据。
                var member = item.Members.FirstOrDefault(m => m.MemberName == columns[index]);
                cells[index] = member is null ? null : GridCell(member, options);
            }

            rows.Add(cells);
        }

        // 元素上限把序列截断时总行数未知：与 SQL 结果集同一约定（null 表示还有更多）。
        var total = truncated || list.IsTruncated ? (int?)null : rows.Count;
        return new GridPayload(columns ?? new[] { "Value" }, rows, total);
    }

    /// <summary>单元格文本：null 落成 null（不是 "null" 字符串），嵌套结构压成单行。</summary>
    private string? GridCell(ObjectNode node, FormatOptions options) => node switch
    {
        ScalarNode { IsNull: true } => null,
        ScalarNode scalar => scalar.Text,
        // 网格按行渲染，带换行的文本会把行高撑开（与 HTML 解析那条路一致）。
        _ => CollapseCellText(_text.Format(node, options)),
    };

    private static string CollapseCellText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// 把单个值按 Dump 同一套规则（含标题外的一切格式化）转成结果区 HTML。
    /// </summary>
    /// <remarks>
    /// 给 <c>Util.HorizontalRun</c> / <c>VerticalRun</c> 这类「组合输出」用：
    /// 每个元素单独格式化再拼一层布局，与 <c>.Dump()</c> 出来的单元格长得一样，
    /// 不为组合输出另写一套格式化。
    /// </remarks>
    public string FormatValue(object? value) =>
        value is null
            ? "<span class=\"lp-null\">null</span>"
            : _html.Format(_builder.Build(value, Limits), FormatOptions);
}
