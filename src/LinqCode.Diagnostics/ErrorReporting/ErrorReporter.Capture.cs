using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

public sealed partial class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
{
    // 上报主体：脱敏、去重分组、限流、逐 sink 投递（失败只记一次日志，不影响其它 sink）。
    private string Capture(Exception exception, ErrorContext context)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return NoReportId;
        }

        exception = ErrorNormalizer.Unwrap(exception);

        // 分类器把「取消 / 用户脚本错误 / 调用点标记的预期错误」挡掉：
        // 这件事过去靠每个调用点记得填 IsExpected，漏一个就变成崩溃报告。
        var classification = ErrorClassifier.Classify(exception, context);
        if (!classification.ShouldReport)
        {
            return NoReportId;
        }

        if (!_options.Enabled)
        {
            return NoReportId;
        }

        // 显式归类比调用点给的默认值更可信（例如调用点忘了填、异常本身能说明来源）。
        context = context with { Source = classification.Source };

        var now = DateTimeOffset.UtcNow;
        var fingerprint = ErrorFingerprint.Compute(exception, context.Source, context.ComponentId);

        ErrorReport report;
        lock (_gate)
        {
            if (!_groups.TryGetValue(fingerprint, out var group))
            {
                group = new GroupState(fingerprint, context, now, exception.GetType().FullName ?? exception.GetType().Name);
                _groups.Add(fingerprint, group);
                TrimGroups();
            }

            group.Count++;
            group.LastSeen = now;
            if (now - group.LastEmitted < _options.DedupeWindow && group.ReportId is not null)
            {
                group.Suppressed++;
                return group.ReportId;
            }

            // 限流放在去重之后：同一个故障仍要返回稳定的 ReportId，被限的只是“新一轮写出”。
            var rateKey = RateKey(context);
            if (!_limiter.TryAcquire(rateKey, RateLimit(context), now))
            {
                group.Suppressed++;
                return group.ReportId ?? NoReportId;
            }

            var reportId = Guid.NewGuid().ToString("N")[..8];
            var suppressed = group.Suppressed;
            group.Suppressed = 0;
            group.LastEmitted = now;
            group.ReportId = reportId;
            group.Source = context.Source;
            group.ExceptionType = exception.GetType().FullName ?? exception.GetType().Name;
            group.Message = Sanitize(exception.Message);
            _lastReportId = reportId;

            report = new ErrorReport(
                reportId,
                fingerprint,
                context.Source,
                context.Severity,
                group.ExceptionType,
                group.Message,
                Sanitize(exception.ToString()),
                context.ComponentId,
                context.ModuleId,
                context.PluginId,
                context.DriverId,
                context.Operation,
                context.CorrelationId ?? _correlation.Value,
                now,
                suppressed,
                Sanitize(context.Attributes));

            _recent.Enqueue(report);
            _recentById[reportId] = report;
            TrimRecent();
        }

        _logger.LogError(
            exception,
            "错误报告 ReportId={ReportId} Fingerprint={Fingerprint} Source={Source} Component={Component} Plugin={PluginId} Driver={DriverId} Suppressed={Suppressed}",
            report.ReportId,
            report.Fingerprint,
            report.Source,
            report.ComponentId,
            report.PluginId,
            report.DriverId,
            report.SuppressedCount);

        foreach (var sink in _sinks)
        {
            try
            {
                sink.Write(report);
            }
            catch (Exception sinkException)
            {
                LogSinkFailure(sink, sinkException, "写入");
            }
        }

        return report.ReportId;
    }
}
