using System.Text.RegularExpressions;

namespace LinqCode.AI.Safety;

/// <summary>日志与错误消息的统一脱敏；脚本正文只保留长度或哈希。</summary>
public static partial class Redactor
{
    private const int DefaultMaxLength = 2000;

    public static string Redact(string? value, int maxLength = DefaultMaxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var redacted = AuthorizationPattern().Replace(value, "Authorization: ***");
        redacted = ApiKeyPattern().Replace(redacted, "$1=***");
        redacted = SecretTokenPattern().Replace(redacted, "***");
        if (redacted.Length <= maxLength)
        {
            return redacted;
        }

        return redacted[..maxLength] + "…";
    }

    public static string DescribeScript(string? script)
    {
        if (string.IsNullOrEmpty(script))
        {
            return "len=0";
        }

        return $"len={script.Length}";
    }

    [GeneratedRegex(
        @"(?i)\bauthorization\s*[:=]\s*(?:bearer\s+)?[^\s,;""']+",
        RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationPattern();

    [GeneratedRegex(
        @"(?i)\b(api[_-]?key|access[_-]?token|password|secret)\s*[:=]\s*(?:""[^""]*""|'[^']*'|[^\s,;]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyPattern();

    [GeneratedRegex(
        @"\bsk-[A-Za-z0-9_\-]{8,}\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretTokenPattern();
}