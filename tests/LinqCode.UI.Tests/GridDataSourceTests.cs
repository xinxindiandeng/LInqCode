using System.Diagnostics;
using LinqCode.Abstractions.Results;
using LinqCode.UI.Grid;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class GridDataSourceTests
{
    [Fact]
    public async Task PagesCollectionAndReportsTotal()
    {
        var source = new GridDataSource(Enumerable.Range(0, 1000).ToList());

        var first = await source.LoadPageAsync(0, 100, CancellationToken.None);
        var tail = await source.LoadPageAsync(990, 20, CancellationToken.None);

        Assert.Equal(100, first.Items.Count);
        Assert.Equal(1000, first.TotalCount);
        Assert.Equal(0, first.Offset);
        Assert.Equal(10, tail.Items.Count);
        Assert.Equal(990, tail.Offset);
        Assert.Equal(990, tail.Items[0]);
    }

    [Fact]
    public async Task StreamsOnlyTheRequestedPage()
    {
        var page = await new GridDataSource(Infinite()).LoadPageAsync(5000, 3, CancellationToken.None);

        Assert.Equal(new object?[] { 5000, 5001, 5002 }, page.Items);
        Assert.Null(page.TotalCount);
    }

    /// <summary>流式源翻页要复用已读前缀，不能每页都从 0 重新枚举（旧实现总计 O(n²)）。</summary>
    [Fact]
    public async Task StreamingSourceReusesEnumeratedPrefix()
    {
        var pulls = 0;
        IEnumerable<int> Counting()
        {
            for (var index = 0; index < 10; index++)
            {
                pulls++;
                yield return index;
            }
        }

        var source = new GridDataSource(Counting());

        var first = await source.LoadPageAsync(0, 3, CancellationToken.None);
        var second = await source.LoadPageAsync(3, 3, CancellationToken.None);

        Assert.Equal(new object?[] { 0, 1, 2 }, first.Items);
        Assert.Equal(new object?[] { 3, 4, 5 }, second.Items);
        Assert.Equal(6, pulls);
    }

    [Fact]
    public async Task StreamingSourceReportsTotalOnceExhausted()
    {
        var source = new GridDataSource(Enumerable.Range(0, 5).Where(_ => true));

        var page = await source.LoadPageAsync(0, 10, CancellationToken.None);

        Assert.Equal(5, page.Items.Count);
        Assert.Equal(5, page.TotalCount);
    }

    [Fact]
    public async Task PreCanceledTokenStopsEnumeration()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var source = new GridDataSource(Enumerable.Range(0, 100).ToList());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => source.LoadPageAsync(0, 10, cancellation.Token));
    }

    [Fact]
    public void InfersColumnsFromAnonymousType()
    {
        var rows = Enumerable.Range(1, 1000)
            .Select(index => new { Id = index, Name = "row-" + index, Value = index * 0.5 })
            .ToList();
        var source = new GridDataSource(rows);

        var columns = source.InferColumns();

        Assert.Equal(["Id", "Name", "Value"], columns.Select(column => column.Name));
        Assert.Equal(typeof(int), columns[0].Type);
        Assert.Equal(typeof(string), columns[1].Type);
        Assert.Equal(typeof(double), columns[2].Type);
    }

    [Fact]
    public void InfersDictionaryAndScalarColumns()
    {
        var dictionary = new List<Dictionary<string, object?>>
        {
            new() { ["Id"] = 1, ["Name"] = "a" },
        };

        Assert.Equal(["Id", "Name"], new GridDataSource(dictionary).InferColumns().Select(column => column.Name));

        var column = Assert.Single(new GridDataSource(new[] { 1, 2, 3 }).InferColumns());
        Assert.Equal("Value", column.Name);
        Assert.Equal(typeof(int), column.Type);
    }

    [Fact]
    public void CopyRowsAlignsEveryLine()
    {
        var rows = Enumerable.Range(1, 1000)
            .Select(index => new { Id = index, Name = "row-" + index, Value = index * 0.5 })
            .ToList();
        var source = new GridDataSource(rows);

        var text = source.CopyRows(rows);
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(1001, lines.Length);
        Assert.Equal("Id\tName\tValue", lines[0]);
        Assert.All(lines.Skip(1), line => Assert.Equal(3, line.Split('\t').Length));
        Assert.StartsWith("1\trow-1\t0.5", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void CopyRowsSanitizesEmbeddedSeparators()
    {
        var rows = new[] { new { Id = 1, Name = "a\tb\nc", Value = 2.0 } };
        var text = new GridDataSource(rows).CopyRows(rows);

        Assert.Contains("a b c", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ToCsvWritesHeaderAndInvariantValues()
    {
        var rows = new[] { new { Id = 1, Price = 2.5, When = new DateTime(2026, 11, 12, 8, 30, 0, DateTimeKind.Utc) } };
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var text = new GridDataSource(rows).ToCsv(rows);

            var lines = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("Id,Price,When", lines[0]);
            Assert.StartsWith("1,2.5,2026-11-12T08:30:00", lines[1], StringComparison.Ordinal);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ToCsvEscapesCommasQuotesAndNewlines()
    {
        var rows = new[] { new { Name = "a,b", Note = "say \"hi\"", Text = "line1\nline2" } };
        var text = new GridDataSource(rows).ToCsv(rows);

        Assert.Contains("\"a,b\"", text, StringComparison.Ordinal);
        Assert.Contains("\"say \"\"hi\"\"\"", text, StringComparison.Ordinal);
        Assert.Contains("\"line1\nline2\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ToCsvCanOmitHeader()
    {
        var rows = new[] { new { Id = 7 } };
        var text = new GridDataSource(rows).ToCsv(rows, includeHeaders: false);

        Assert.Equal("7" + Environment.NewLine, text);
    }

    [Fact]
    public async Task ImplementsGridSourceContract()
    {
        IGridSource grid = new GridDataSource(Enumerable.Range(0, 10).ToList());

        var page = await grid.GetPageAsync(0, 2, CancellationToken.None);

        Assert.Equal(2, page.Rows.Count);
        Assert.Equal(10, page.TotalRows);
        Assert.Equal(["0"], page.Rows[0]);
    }

    [Fact]
    public async Task FirstPageOfMillionRowsIsFast()
    {
        var million = Enumerable.Range(0, 1_000_000).ToList();
        var source = new GridDataSource(million);
        var stopwatch = Stopwatch.StartNew();

        var page = await source.LoadPageAsync(0, 100, CancellationToken.None);

        stopwatch.Stop();
        Assert.Equal(100, page.Items.Count);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(300), $"首屏耗时 {stopwatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void SortByOrdersNumbersAndFallsBackToTextForMixedColumns()
    {
        var numericRows = new List<Dictionary<string, string?>>
        {
            new() { ["值"] = "9" },
            new() { ["值"] = "100" },
            new() { ["值"] = "20" },
        };
        var source = new GridDataSource(numericRows);
        Assert.True(source.CanSort);

        var ascending = source.SortBy(0, descending: false);
        Assert.NotNull(ascending);
        Assert.Equal(["9", "20", "100"], Values(ascending));

        var mixedRows = new List<Dictionary<string, string?>>
        {
            new() { ["值"] = "9" },
            new() { ["值"] = "10" },
            new() { ["值"] = "1a" },
        };
        var mixed = new GridDataSource(mixedRows).SortBy(0, descending: false);
        Assert.NotNull(mixed);
        Assert.Equal(["10", "1a", "9"], Values(mixed));
    }

    [Fact]
    public void SortByKeepsEqualRowsStableAndEmptyCellsFirst()
    {
        var rows = new List<Dictionary<string, string?>>
        {
            new() { ["值"] = "2", ["序"] = "a" },
            new() { ["值"] = "", ["序"] = "b" },
            new() { ["值"] = "2", ["序"] = "c" },
        };
        var source = new GridDataSource(rows);

        var ascending = source.SortBy(0, descending: false);
        Assert.NotNull(ascending);
        Assert.Equal(["b", "a", "c"], ascending.Cast<Dictionary<string, string?>>().Select(row => row["序"]));
    }

    [Fact]
    public void StreamingSourceIsNotSortable()
    {
        var source = new GridDataSource(Enumerable.Range(0, 5).Where(_ => true));

        Assert.False(source.CanSort);
        Assert.Null(source.SortBy(0, descending: false));
    }

    private static string[] Values(IReadOnlyList<object?> rows) =>
        [.. rows.Cast<Dictionary<string, string?>>().Select(row => row["值"] ?? string.Empty)];

    private static IEnumerable<int> Infinite()
    {
        var value = 0;
        while (true)
        {
            yield return value++;
        }
    }
}
