using System.Text.RegularExpressions;

namespace LinqCode.Diagnostics.Redaction;

/// <summary>日志脱敏。所有日志输出必须经过这里，避免调用点遗漏。</summary>
public static partial class Redactor
{
    private const string Mask = "***";

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = ConnectionSecretRegex().Replace(text, m => m.Groups["key"].Value + Mask);
        result = ApiKeyRegex().Replace(result, "sk-" + Mask);
        result = BearerRegex().Replace(result, "Bearer " + Mask);
        result = UserPathRegex().Replace(result, "%USERPROFILE%");
        return result;
    }

    public static bool ContainsSecret(string? text) =>
        !string.IsNullOrEmpty(text)
        && (ConnectionSecretRegex().IsMatch(text) || ApiKeyRegex().IsMatch(text) || BearerRegex().IsMatch(text));

    [GeneratedRegex(
        @"(?<key>\b(?:password|pwd|user\s*id|uid|api[_-]?key|token|secret)\s*=\s*)(?:""[^""]*""|'[^']*'|[^;,\s}]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionSecretRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9._\-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserPathRegex();
}
