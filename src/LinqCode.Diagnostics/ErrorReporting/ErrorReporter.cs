using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>
/// 统一错误上报：归一化、指纹、去重限流、内存查询和 Sink fan-out。
/// 调用方仍负责继续抛出（内核/插件）或转业务结果（驱动）。
/// </summary>
public sealed partial class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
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
}
