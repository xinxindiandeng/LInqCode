using LinqCode.Abstractions.Execution;

namespace LinqCode.Abstractions.Results;

public interface IResultSink
{
    Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken);

    Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken);

    /// <summary>
    /// 批量写入结果块（宿主攒够一批后一次发过来）。
    /// </summary>
    /// <remarks>
    /// 默认实现逐块转给 <see cref="WriteAsync"/>，既有实现与测试无需改动；
    /// 跨进程链路上的落点（进程会话的转发器）应覆写它，才能真正把 N 次 RPC 合成 1 次。
    /// </remarks>
    async Task WriteBatchAsync(IReadOnlyList<ResultChunk> chunks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        foreach (var chunk in chunks)
        {
            await WriteAsync(chunk, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// 结果块攒批缓冲：把零散的结果块合成一批再发送，减少跨进程往返次数。
/// </summary>
/// <remarks>
/// 是否凑满只按「条数 + 估算字节」判断。字节数是各字符串长度之和的粗略量级，
/// 与真实 JSON 载荷同一数量级即可 —— 精确值要序列化一遍才知道，那反而更贵。
/// 上限是估算偏差：极端嵌套/转义内容会让实际载荷比估算偏大，但只影响批大小，不影响正确性。
/// </remarks>
public sealed class ResultBatchBuffer
{
    private readonly int _maxCount;
    private readonly long _maxBytes;
    private readonly List<ResultChunk> _items = [];
    private long _bytes;

    /// <param name="maxCount">一批最多多少块。</param>
    /// <param name="maxBytes">一批最多多少（估算）字符。</param>
    public ResultBatchBuffer(int maxCount = 64, long maxBytes = 256 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _maxCount = maxCount;
        _maxBytes = maxBytes;
    }

    public int Count => _items.Count;

    /// <summary>加入一块；返回 <see langword="true"/> 表示已凑满，调用方应立即取走发送。</summary>
    public bool Add(ResultChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        _items.Add(chunk);
        _bytes += EstimateSize(chunk);
        return _items.Count >= _maxCount || _bytes >= _maxBytes;
    }

    /// <summary>取走当前缓冲（返回快照并清零）；空缓冲返回空数组。</summary>
    public IReadOnlyList<ResultChunk> Drain()
    {
        if (_items.Count == 0)
        {
            return Array.Empty<ResultChunk>();
        }

        var batch = _items.ToArray();
        _items.Clear();
        _bytes = 0;
        return batch;
    }

    /// <summary>单块载荷的粗略体积：各字符串字段长度之和 + 固定头开销。</summary>
    internal static long EstimateSize(ResultChunk chunk)
    {
        long size = 64;
        size += chunk.Title?.Length ?? 0;
        size += chunk.Text?.Length ?? 0;
        size += chunk.Html?.Length ?? 0;
        size += chunk.Slot?.Length ?? 0;
        if (chunk.Error is { } error)
        {
            size += (error.Message?.Length ?? 0) + (error.Details?.Length ?? 0);
        }

        if (chunk.Grid is { } grid)
        {
            // 逐格累加会把估算本身做成 O(行×列)；按格数给一个固定量级即可。
            size += (long)grid.Columns.Count * Math.Max(grid.Rows.Count, 1) * 8;
        }

        if (chunk.Chart is not null)
        {
            size += 1024;
        }

        return size;
    }
}
