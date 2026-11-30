using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

public sealed partial class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
{
    // 对外面：关联 id、上报入口、冲刷、最近列表/分组、释放。上报入口只做参数归一，真正的活给 Capture。
    public IDisposable BeginCorrelation(string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        var previous = _correlation.Value;
        _correlation.Value = correlationId;
        return new CorrelationScope(this, previous);
    }

    public string Report(Exception exception, string source)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Capture(exception, LegacyContext(source));
    }

    public string Report(Exception exception, ErrorContext context)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(context);
        return Capture(exception, context);
    }

    public void Flush()
    {
        foreach (var sink in _sinks)
        {
            try
            {
                sink.Flush();
            }
            catch (Exception exception)
            {
                LogSinkFailure(sink, exception, "刷新");
            }
        }
    }

    public IReadOnlyList<ErrorReport> Recent(int limit = 100)
    {
        var take = Math.Clamp(limit, 0, _options.RecentCapacity);
        lock (_gate)
        {
            return _recent.Reverse().Take(take).ToArray();
        }
    }

    public ErrorReport? Find(string reportId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        lock (_gate)
        {
            return _recentById.TryGetValue(reportId, out var report) ? report : null;
        }
    }

    public IReadOnlyList<ErrorGroup> Groups(int limit = 100)
    {
        var take = Math.Clamp(limit, 0, _options.MaxGroups);
        lock (_gate)
        {
            return _groups.Values
                .OrderByDescending(group => group.LastSeen)
                .Take(take)
                .Select(group => group.ToRecord())
                .ToArray();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Flush();
        foreach (var sink in _sinks)
        {
            if (sink is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception exception)
                {
                    LogSinkFailure(sink, exception, "释放");
                }
            }
        }
    }
}
