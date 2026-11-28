using LinqCode.Abstractions.Results;

namespace LinqCode.UI.Results;

/// <summary>
/// 结果集行缓存。流式结果逐块到达时，每次 Rebuild 都会遍历全部 Grid 块；
/// 若每次都 ToRows（每行每列 new Dictionary），N 块累计 O(N²) 次字典分配。
/// 这里按 chunk 的**引用**缓存已转换的行，只有新块或行数变化时才重算。
/// </summary>
internal sealed class ResultSetRowCache
{
    private sealed record Entry(int RowCount, IReadOnlyList<IDictionary<string, string?>> Rows);

    // ResultChunk 是 record，默认按值比较（会逐字段比对 Html 大字符串），必须用引用相等。
    private readonly Dictionary<ResultChunk, Entry> _entries =
        new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<IDictionary<string, string?>> GetOrAdd(ResultChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var grid = chunk.Grid
            ?? throw new ArgumentException("结果块没有 Grid 载荷。", nameof(chunk));

        // rowCount 参与判定：GridPayload.Rows 的底层列表可能在流式期间追加。
        var rowCount = grid.Rows.Count;
        if (_entries.TryGetValue(chunk, out var cached) && cached.RowCount == rowCount)
        {
            return cached.Rows;
        }

        var rows = ToRows(grid);
        _entries[chunk] = new Entry(rowCount, rows);
        return rows;
    }

    /// <summary>淘汰当前结果集之外的块，避免换文档后长期持有已不显示的大表。</summary>
    public void RetainOnly(IReadOnlyList<ResultChunk> liveChunks)
    {
        var live = new HashSet<ResultChunk>(liveChunks.Count, ReferenceEqualityComparer.Instance);
        foreach (var chunk in liveChunks)
        {
            live.Add(chunk);
        }

        if (_entries.Count <= live.Count)
        {
            return;
        }

        foreach (var stale in _entries.Keys.Where(key => !live.Contains(key)).ToArray())
        {
            _entries.Remove(stale);
        }
    }

    private static IReadOnlyList<IDictionary<string, string?>> ToRows(GridPayload grid)
    {
        var names = new List<string>(grid.Columns.Count);
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in grid.Columns)
        {
            var name = string.IsNullOrEmpty(column) ? "Column" : column;
            if (used.TryGetValue(name, out var count))
            {
                used[name] = count + 1;
                name = $"{name} ({count + 1})";
            }
            else
            {
                used[name] = 1;
            }

            names.Add(name);
        }

        var rows = new List<IDictionary<string, string?>>(grid.Rows.Count);
        foreach (var values in grid.Rows)
        {
            var row = new Dictionary<string, string?>(names.Count, StringComparer.Ordinal);
            for (var index = 0; index < names.Count; index++)
            {
                row[names[index]] = index < values.Count ? values[index] : null;
            }

            rows.Add(row);
        }

        return rows;
    }
}
