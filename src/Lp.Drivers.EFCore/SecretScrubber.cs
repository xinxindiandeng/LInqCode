using System.Text.RegularExpressions;

namespace Lp.Drivers.EFCore;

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

    [GeneratedRegex(@"(?i)\b(password|pwd)\s*=\s*[^;]*")]
    private static partial Regex PasswordPattern();
}
