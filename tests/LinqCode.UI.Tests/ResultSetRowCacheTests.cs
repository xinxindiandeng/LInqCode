using LinqCode.Abstractions.Results;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class ResultSetRowCacheTests
{
    private static ResultChunk GridChunk(IReadOnlyList<IReadOnlyList<string?>> rows) =>
        new("q", 0, ResultPayloadKind.Grid, null, null, null, null, DateTimeOffset.UnixEpoch,
            new GridPayload(["A", "B"], rows, rows.Count));

    [Fact]
    public void SameReferenceReusesRows()
    {
        var cache = new ResultSetRowCache();
        var chunk = GridChunk([new[] { "1", "2" }]);

        var first = cache.GetOrAdd(chunk);
        var second = cache.GetOrAdd(chunk);

        Assert.Same(first, second);
    }

    [Fact]
    public void DistinctChunksDoNotShareRows()
    {
        var cache = new ResultSetRowCache();
        var first = GridChunk([new[] { "1", "2" }]);
        var second = GridChunk([new[] { "1", "2" }]);

        Assert.NotSame(cache.GetOrAdd(first), cache.GetOrAdd(second));
    }

    [Fact]
    public void AppendedRowsForceRecompute()
    {
        var cache = new ResultSetRowCache();
        var rows = new List<IReadOnlyList<string?>> { new[] { "1", "2" } };
        var chunk = GridChunk(rows);

        var before = cache.GetOrAdd(chunk);
        rows.Add(new[] { "3", "4" });
        var after = cache.GetOrAdd(chunk);

        Assert.NotSame(before, after);
        Assert.Single(before);
        Assert.Equal(2, after.Count);
    }

    [Fact]
    public void RetainOnlyDropsStaleChunks()
    {
        var cache = new ResultSetRowCache();
        var stale = GridChunk([new[] { "1", "2" }]);
        var current = GridChunk([new[] { "3", "4" }]);
        var staleRows = cache.GetOrAdd(stale);
        var currentRows = cache.GetOrAdd(current);

        cache.RetainOnly([current]);

        Assert.NotSame(staleRows, cache.GetOrAdd(stale));
        Assert.Same(currentRows, cache.GetOrAdd(current));
    }

    [Fact]
    public void NullCellsStayNullSoExportDoesNotInventAValue()
    {
        var cache = new ResultSetRowCache();
        var chunk = GridChunk([new string?[] { null, "2" }]);

        var rows = cache.GetOrAdd(chunk);

        // 显示层（GridView.BuildTable）才把空值画成 null；缓存必须留原值，
        // 否则 CSV 导出会把 NULL 写成字符串 "null"。
        Assert.Null(rows[0]["A"]);
        Assert.Equal("2", rows[0]["B"]);
    }

    [Fact]
    public void EmptyAndDuplicateColumnsKeepTheirOriginalNaming()
    {
        var cache = new ResultSetRowCache();
        var chunk = new ResultChunk(
            "q", 0, ResultPayloadKind.Grid, null, null, null, null, DateTimeOffset.UnixEpoch,
            new GridPayload(["", "A", "A"], [new[] { "1", "2", "3" }], 1));

        var rows = cache.GetOrAdd(chunk);

        Assert.Equal(new[] { "Column", "A", "A (2)" }, rows[0].Keys.ToArray());
        Assert.Equal("3", rows[0]["A (2)"]);
    }

    [Fact]
    public void ChunkWithoutGridIsRejected()
    {
        var cache = new ResultSetRowCache();
        var chunk = new ResultChunk("q", 0, ResultPayloadKind.Text, null, "text", null, null, DateTimeOffset.UnixEpoch);

        Assert.Throws<ArgumentException>(() => cache.GetOrAdd(chunk));
    }
}
