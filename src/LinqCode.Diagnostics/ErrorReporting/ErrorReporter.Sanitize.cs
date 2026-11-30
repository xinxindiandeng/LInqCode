using System.Collections.Concurrent;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

public sealed partial class ErrorReporter : IErrorReporter, IDiagnosticsQuery, IDisposable
{
    // 脱敏：文本与附加字段两条路径。任何新增字段都要经过这里才允许落盘。
    /// <summary>文本出口统一走这里：先归一化机器相关路径，再脱敏。</summary>
    private static string Sanitize(string text) =>
        Redactor.Redact(ErrorNormalizer.NormalizePaths(text));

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
}
