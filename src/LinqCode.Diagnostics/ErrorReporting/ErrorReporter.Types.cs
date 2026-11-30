using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

public sealed partial class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
{
    // 内部类型：关联作用域、分组状态。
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
