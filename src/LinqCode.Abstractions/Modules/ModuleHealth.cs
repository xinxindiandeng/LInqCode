namespace LinqCode.Abstractions.Modules;

/// <summary>
/// 滑动窗口失败计数；达到阈值后由调用方决定是否熔断。
/// 放在 Abstractions 是因为内核与插件宿主都要用它，而架构约束禁止 PluginHost 引用 LinqCode.Modularity。
/// </summary>
public sealed class ModuleHealth : IModuleHealth
{
    private readonly TimeSpan _window;
    private readonly int _threshold;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _failures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _lastError = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ModuleHealth(TimeSpan failureWindow, int failureThreshold)
        : this(failureWindow, failureThreshold, static () => DateTimeOffset.UtcNow)
    {
    }

    public ModuleHealth(TimeSpan failureWindow, int failureThreshold, Func<DateTimeOffset> clock)
    {
        _threshold = Math.Max(1, failureThreshold);
        _window = failureWindow > TimeSpan.Zero ? failureWindow : TimeSpan.FromMinutes(1);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>计数窗口。</summary>
    public TimeSpan Window => _window;

    /// <summary>触发熔断所需的窗口内失败次数。</summary>
    public int Threshold => _threshold;

    public void RecordSuccess(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            _failures.Remove(moduleId);
            _lastError.Remove(moduleId);
        }
    }

    public bool RecordFailure(string moduleId, string errorCode)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        var now = _clock();
        lock (_gate)
        {
            if (!_failures.TryGetValue(moduleId, out var queue))
            {
                queue = new Queue<DateTimeOffset>();
                _failures[moduleId] = queue;
            }

            while (queue.Count > 0 && now - queue.Peek() > _window)
            {
                queue.Dequeue();
            }

            queue.Enqueue(now);
            _lastError[moduleId] = errorCode;
            return queue.Count >= _threshold;
        }
    }

    public void Reset(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            _failures.Remove(moduleId);
            _lastError.Remove(moduleId);
        }
    }

    public int Count(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            return _failures.TryGetValue(moduleId, out var queue) ? queue.Count : 0;
        }
    }

    public string? LastErrorCode(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            return _lastError.GetValueOrDefault(moduleId);
        }
    }
}
