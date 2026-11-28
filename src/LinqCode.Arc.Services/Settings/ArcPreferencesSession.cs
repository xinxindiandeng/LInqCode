namespace LinqCode.Arc.Services.Settings;

/// <summary>当前设置快照 + 落盘：界面只跟它打交道，不直接碰文件。</summary>
/// <remarks>
/// <para>
/// 主题、字号、面板显隐等开关连续变化时（拖字号滑块、反复切主题），
/// 每次都同步写一份 JSON 会让界面卡顿并反复冲刷磁盘。这里把落盘防抖：
/// <see cref="Current"/> 立即更新供界面读取，真正写文件延后到安静 400ms 之后，
/// 窗口期内多次改动只写最后一次。
/// </para>
/// <para>
/// 防抖不能丢配置：退出时由 <see cref="Flush"/>（<see cref="Dispose"/> 自动调用）
/// 立即收割待写快照。写盘失败只吞 IO 异常——内存快照仍在，下次改动会重试。
/// </para>
/// </remarks>
public sealed class ArcPreferencesSession : IDisposable
{
    internal static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);

    private readonly ArcSettingsStore _store;
    private readonly object _gate = new();
    private Timer? _timer;
    private ArcPreferences? _pending;
    private bool _disposed;

    public ArcPreferencesSession(ArcSettingsStore store, ArcPreferences current)
    {
        _store = store;
        Current = current.Normalize();
    }

    public ArcPreferences Current { get; private set; }

    public void Save(ArcPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        var normalized = preferences.Normalize();
        ArcPreferences? immediate;
        lock (_gate)
        {
            Current = normalized;
            if (_disposed)
            {
                // 退出阶段来的改动没有定时器可用了：直接同步落盘，绝不丢配置。
                immediate = normalized;
                _pending = null;
            }
            else
            {
                immediate = null;
                _pending = normalized;
                _timer ??= new Timer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _timer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
            }
        }

        if (immediate is not null)
        {
            Persist(immediate);
        }
    }

    /// <summary>立即把待写快照落盘（退出兜底）；无待写内容时是空操作，可重复调用。</summary>
    public void Flush()
    {
        ArcPreferences? snapshot;
        lock (_gate)
        {
            _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            snapshot = _pending;
            _pending = null;
        }

        Persist(snapshot);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Flush();
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void OnTimer(object? state) => Flush();

    private void Persist(ArcPreferences? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        try
        {
            _store.Save(snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 磁盘满、目录被锁、权限不足：内存快照仍在，下次改动会连同最新值一起重试。
        }
    }
}
