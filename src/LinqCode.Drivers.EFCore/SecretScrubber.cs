using System.Text.RegularExpressions;

namespace LinqCode.Drivers.EFCore;

/// <summary>驱动错误信息在返回 UI 前去掉连接串中的密码段（AC-DRV-05）。</summary>
internal static partial class SecretScrubber
{
    public static string Scrub(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "连接失败。";
        }

        return PasswordPattern().Replace(message, "$1=***");
    }

    // 与 LinqCode.Diagnostics.Redactor 的连接串脱敏键保持一致：除 password/pwd 外，
    // user id/uid、api key、token、secret、authentication 同样会泄露凭据。
    [GeneratedRegex(
        @"(?i)\b(password|pwd|user\s*id|uid|api[_-]?key|token|secret|authentication)\s*=\s*[^;]*",
        RegexOptions.CultureInvariant)]
    private static partial Regex PasswordPattern();
}
