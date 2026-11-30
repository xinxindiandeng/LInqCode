using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

public sealed partial class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
{
    // 限流：按 context 生成 rate key，再取桶。
    private static string RateKey(ErrorContext context) =>
        string.IsNullOrEmpty(context.PluginId)
            ? $"{context.Source}:{context.ComponentId ?? "-"}"
            : $"plugin:{context.PluginId}";

    private int RateLimit(ErrorContext context) =>
        string.IsNullOrEmpty(context.PluginId)
            ? _options.RateLimitPerMinute
            : _options.PluginRateLimitPerMinute;
}
