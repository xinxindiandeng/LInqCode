using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

public sealed partial class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
{
    // 维护：旧式调用的 context 补齐、两个环形窗口的裁剪、sink 失败节流。
    private static ErrorContext LegacyContext(string source)
    {
        if (Enum.TryParse<ErrorSource>(source, ignoreCase: true, out var parsed) &&
            !int.TryParse(source, out _))
        {
            return new ErrorContext { Source = parsed, ComponentId = source };
        }

        return new ErrorContext
        {
            Source = ErrorSource.Application,
            ComponentId = source,
            Operation = source,
        };
    }

    private void TrimGroups()
    {
        while (_groups.Count > _options.MaxGroups)
        {
            var oldest = _groups.Values.OrderBy(group => group.LastSeen).First();
            _groups.Remove(oldest.Fingerprint);
        }
    }

    private void TrimRecent()
    {
        while (_recent.Count > _options.RecentCapacity)
        {
            var removed = _recent.Dequeue();
            _recentById.Remove(removed.ReportId);
        }
    }

    private void LogSinkFailure(IErrorSink sink, Exception exception, string operation)
    {
        var now = DateTimeOffset.UtcNow;
        if (_sinkFailures.TryGetValue(sink, out var last) && now - last < FallbackLogWindow)
        {
            return;
        }

        _sinkFailures[sink] = now;
        _logger.LogWarning(
            exception,
            "错误 Sink {Operation}失败，已回退日志：{Sink}",
            operation,
            sink.GetType().FullName);
    }
}
