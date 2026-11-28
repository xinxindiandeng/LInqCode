using System.Globalization;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 结果侧的测试替身：造表格、造行。
/// </summary>
/// <remarks>
/// 分页、复制、导出、结果集选择器这四套用例都要「一张带 N 行的表」，
/// 各写一份的话列宽/宽度参数一改就得改四处。
/// </remarks>
internal static class ResultDoubles
{
    /// <summary>造一张表：列宽统一给 80（列宽只影响界面排版，不影响这里的断言）。</summary>
    public static GridResult Grid(string[] headers, params string[][] rows) => new(
        "表格",
        [.. headers.Select(header => new GridColumn(header, 80))],
        [.. rows.Select(cells => new GridRow([.. cells.Select(cell => new GridCell(cell, 80))]))]);

    /// <summary>单列多行，行号从 1 开始——分页断言要对着行号看。</summary>
    public static GridResult NumberedGrid(int count) => Grid(["序号"], [.. NumberRows(count)]);

    public static string[][] NumberRows(int count) =>
        [.. Enumerable.Range(1, count).Select(index => new[] { index.ToString(CultureInfo.InvariantCulture) })];

    /// <summary>造一列方法：IL 行带偏移，用来验证三栏按偏移同步选中。</summary>
    public static IReadOnlyList<IlLine> Il(params int[] offsets) =>
        [.. offsets.Select(offset => new IlLine(offset, $"IL_{offset:x4}", "nop", string.Empty))];
}
