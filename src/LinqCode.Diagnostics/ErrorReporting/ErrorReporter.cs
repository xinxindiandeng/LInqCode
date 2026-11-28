using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>
/// 统一错误上报：归一化、指纹、去重限流、内存查询和 Sink fan-out。
/// 调用方仍负责继续抛出（内核/插件）或转业务结果（驱动）。
/// </summary>
public sealed class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
{
    private const string NoReportId = "--------";
    private static readonly TimeSpan FallbackLogWindow = TimeSpan.FromMinutes(1);

    private readonly ILogger<ErrorReporter> _logger;
    private readonly IErrorSink[] _sinks;
    private readonly ErrorReporterOptions _options;
    private readonly ErrorRateLimiter _limiter;
    private readonly object _gate = new();
    private readonly Dictionary<string, GroupState> _groups = new(StringComparer.Ordinal);
    private readonly Queue<ErrorReport> _recent = new();
    private readonly Dictionary<string, ErrorReport> _recentById = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<IErrorSink, DateTimeOffset> _sinkFailures =
        new(ReferenceEqualityComparer.Instance);
    private readonly AsyncLocal<string?> _correlation = new();
    private string? _lastReportId;
    private int _disposed;

    public ErrorReporter(ILogger<ErrorReporter> logger)
        : this(logger, Array.Empty<IErrorSink>())
    {
    }

    public ErrorReporter(
        ILogger<ErrorReporter> logger,
        IEnumerable<IErrorSink> sinks,
        ErrorReporterOptions? options = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentNullException.ThrowIfNull(sinks);
        _sinks = sinks.ToArray();
        _options = options ?? new ErrorReporterOptions();
        _limiter = new ErrorRateLimiter();
    }

    public string? LastReportId
    {
        get
        {
            lock (_gate)
            {
                return _lastReportId;
            }
        }
    }

    public string? CurrentCorrelationId => _correlation.Value;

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

    /// <summary>文本出口统一走这里：先归一化机器相关路径，再脱敏。</summary>
    private static string Sanitize(string text) =>
        Redactor.Redact(ErrorNormalizer.NormalizePaths(text));

    private static string RateKey(ErrorContext context) =>
        string.IsNullOrEmpty(context.PluginId)
            ? $"{context.Source}:{context.ComponentId ?? "-"}"
            : $"plugin:{context.PluginId}";

    private int RateLimit(ErrorContext context) =>
        string.IsNullOrEmpty(context.PluginId)
            ? _options.RateLimitPerMinute
            : _options.PluginRateLimitPerMinute;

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

    private static IReadOnlyDictionary<string, string>? Sanitize(IReadOnlyDictionary<string, string>? attributes)
    {
        if (attributes is null || attributes.Count == 0)
        {
            return null;
        }

        var sanitized = new Dictionary<string, string>(attributes.Count, StringComparer.Ordinal);
        foreach (var pair in attributes)
        {
            sanitized[Redactor.Redact(pair.Key)] = Redactor.Redact(pair.Value);
        }

        return sanitized;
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

    private sealed class CorrelationScope : IDisposable
    {
        private readonly ErrorReporter _owner;
        private readonly string? _previous;

        public CorrelationScope(ErrorReporter owner, string? previous)
        {
            _owner = owner;
            _previous = previous;
        }

        public void Dispose() => _owner._correlation.Value = _previous;
    }

    private sealed class GroupState
    {
        public GroupState(string fingerprint, ErrorContext context, DateTimeOffset now, string exceptionType)
        {
            Fingerprint = fingerprint;
            Source = context.Source;
            ComponentId = context.ComponentId;
            PluginId = context.PluginId;
            ExceptionType = exceptionType;
            Message = string.Empty;
            FirstSeen = now;
            LastSeen = now;
            LastEmitted = DateTimeOffset.MinValue;
        }

        public string Fingerprint { get; }

        public ErrorSource Source { get; set; }

        public string? ComponentId { get; }

        public string? PluginId { get; }

        public string ExceptionType { get; set; }

        public string Message { get; set; }

        public string? ReportId { get; set; }

        public int Count { get; set; }

        public int Suppressed { get; set; }

        public DateTimeOffset FirstSeen { get; }

        public DateTimeOffset LastSeen { get; set; }

        public DateTimeOffset LastEmitted { get; set; }

        public ErrorGroup ToRecord() => new(
            Fingerprint,
            Source,
            ComponentId,
            PluginId,
            ExceptionType,
            Message,
            ReportId ?? NoReportId,
            Count,
            Suppressed,
            FirstSeen,
            LastSeen);
    }
}
