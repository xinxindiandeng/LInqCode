using System.Data;
using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// <c>DataTable</c> / <c>DbDataReader</c> 的 Dump 必须走数据网格，而不是普通对象的反射展开。
/// </summary>
/// <remarks>
/// 审计实测：两行 DataTable 走反射图会掀到 <c>Columns→DataType→Assembly→DefinedTypes</c>，
/// 单块产出 3.6 MB 且没有任何一行业务数据。这里钉住「一列一行、单元格可直接消费」。
/// </remarks>
public sealed class TableDumpTests
{
    [Fact]
    public void DataTableDumpBecomesGridChunk()
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("q", chunks.Add);

        writer.WriteObject(BuildTable(), "订单");

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Grid, chunk.Kind);
        Assert.Equal("订单", chunk.Title);
        Assert.NotNull(chunk.Grid);
        Assert.Equal(["Id", "Name"], chunk.Grid.Columns);
        Assert.Equal(2, chunk.Grid.Rows.Count);
        Assert.Equal<IReadOnlyList<string?>>(["1", "Ada"], chunk.Grid.Rows[0]);
        // DBNull 必须落成 null，而不是把 System.DBNull 文案印进单元格。
        Assert.Equal<IReadOnlyList<string?>>(["2", null], chunk.Grid.Rows[1]);
        Assert.Equal(2, chunk.Grid.TotalRows);

        Assert.Contains("Id\tName", chunk.Text, StringComparison.Ordinal);
        Assert.Contains("Ada", chunk.Text, StringComparison.Ordinal);
        Assert.Contains("<th>Id</th>", chunk.Html, StringComparison.Ordinal);
        // 空值与两个 GUI（Arc、WPF 网格）写法一致：表格里是 null，导出（Text/CSV）才是空。
        Assert.Contains("<td>null</td>", chunk.Html, StringComparison.Ordinal);
        // 反射图的标志性成员不该再出现。
        Assert.DoesNotContain("DefinedTypes", chunk.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void DbDataReaderDumpBecomesGridChunk()
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("q", chunks.Add);

        using var reader = BuildTable().CreateDataReader();
        writer.WriteObject(reader);

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Grid, chunk.Kind);
        Assert.Equal(["Id", "Name"], chunk.Grid!.Columns);
        Assert.Equal<IReadOnlyList<string?>>(["1", "Ada"], chunk.Grid.Rows[0]);
        Assert.Equal(2, chunk.Grid.TotalRows);
    }

    [Fact]
    public void MaxRowsTruncatesTableDump()
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("q", chunks.Add, new FormatOptions { MaxRows = 1 });

        writer.WriteObject(BuildTable());

        var chunk = Assert.Single(chunks);
        Assert.Single(chunk.Grid!.Rows);
        // 截断后总行数未知：与 SQL 结果集同一约定（null 表示还有更多）。
        Assert.Null(chunk.Grid.TotalRows);
        Assert.Contains("(truncated)", chunk.Text, StringComparison.Ordinal);
        Assert.Contains("(truncated)", chunk.Html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 序列的 <c>Dump(toGrid: true)</c> 同样要出结构化网格：审计里它只回了 HTML，
    /// JSON 消费方按 <c>kind=Grid</c> 取表时整条序列凭空消失。
    /// </summary>
    [Fact]
    public void ListDumpToGridBecomesGridChunk()
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("q", chunks.Add, new FormatOptions { EmitGridPayload = true });

        writer.WriteObject(
            new[] { new { Id = 1, Name = (string?)"Ada" }, new { Id = 2, Name = (string?)null } },
            toGrid: true);

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Grid, chunk.Kind);
        // 列名与 HTML 表格同源：成员首次出现顺序。
        Assert.Equal(["Id", "Name"], chunk.Grid!.Columns);
        Assert.Equal(2, chunk.Grid.Rows.Count);
        Assert.Equal<IReadOnlyList<string?>>(["1", "Ada"], chunk.Grid.Rows[0]);
        // null 成员落成 null（不是 "null" 字符串），与 DataTable 那条路一致。
        Assert.Equal<IReadOnlyList<string?>>(["2", null], chunk.Grid.Rows[1]);
        Assert.Equal(2, chunk.Grid.TotalRows);
    }

    /// <summary>标量序列铺不成同构表，按 HTML 的兜底形态给一列 <c>Value</c>。</summary>
    [Fact]
    public void ScalarListDumpToGridUsesValueColumn()
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("q", chunks.Add, new FormatOptions { EmitGridPayload = true });

        writer.WriteObject(new[] { 1, 2, 3 }, toGrid: true);

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Grid, chunk.Kind);
        Assert.Equal(["Value"], chunk.Grid!.Columns);
        Assert.Equal<IReadOnlyList<string?>>(["1"], chunk.Grid.Rows[0]);
        Assert.Equal(3, chunk.Grid.Rows.Count);
    }

    private static DataTable BuildTable()
    {
        var table = new DataTable("People");
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "Ada");
        table.Rows.Add(2, DBNull.Value);
        return table;
    }
}
