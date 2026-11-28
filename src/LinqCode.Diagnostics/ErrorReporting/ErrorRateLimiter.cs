namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>
/// 按组件维度的每分钟配额。指纹去重只能压住「同一个故障反复发生」，
/// 一次风暴若是几十个不同故障，写盘量仍然不受控——这一层负责兜住这种情况。
/// </summary>
public sealed class ErrorRateLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ErrorRateLimiter()
        : this(static () => DateTimeOffset.UtcNow)
    {
    }

    public ErrorRateLimiter(Func<DateTimeOffset> clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>取一个配额；<paramref name="limit"/> ≤ 0 表示不限流。</summary>
    public bool TryAcquire(string key, int limit)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return TryAcquire(key, limit, _clock());
    }

    public bool TryAcquire(string key, int limit, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (limit <= 0)
        {
            return true;
        }

        lock (_gate)
        {
            if (!_buckets.TryGetValue(key, out var bucket))
            {
                bucket = new Bucket(now);
                _buckets[key] = bucket;
            }
            else if (now - bucket.Start >= Window)
            {
                bucket.Start = now;
                bucket.Count = 0;
            }

            if (bucket.Count >= limit)
            {
                bucket.Suppressed++;
                return false;
            }

            bucket.Count++;
            return true;
        }
    }

    /// <summary>被限流掉的条数；诊断导出里用来解释「为什么这次报告比日志少」。</summary>
    public int SuppressedCount(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_gate)
        {
            return _buckets.TryGetValue(key, out var bucket) ? bucket.Suppressed : 0;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _buckets.Clear();
        }
    }

    private sealed class Bucket
    {
        public Bucket(DateTimeOffset start)
        {
            Start = start;
        }

        public DateTimeOffset Start { get; set; }

        public int Count { get; set; }

        public int Suppressed { get; set; }
    }
}
