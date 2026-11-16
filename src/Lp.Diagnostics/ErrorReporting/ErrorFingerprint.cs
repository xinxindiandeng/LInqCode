using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Lp.Diagnostics.ErrorReporting;

/// <summary>稳定指纹：来源 + 组件 + 异常类型 + 归一化消息 + 顶部调用帧，避免每行号变化产生新组。</summary>
public static partial class ErrorFingerprint
{
    private const string Version = "v1";

    public static string Compute(Exception exception, ErrorSource source, string? componentId)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var builder = new StringBuilder(256);
        builder.Append(source).Append('|')
            .Append(componentId ?? string.Empty).Append('|')
            .Append(exception.GetType().FullName).Append('|')
            .Append(Normalize(exception.Message));

        foreach (var frame in TopFrames(exception))
        {
            builder.Append('|').Append(frame);
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Version + ":" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static IEnumerable<string> TopFrames(Exception exception)
    {
        var frames = new StackTrace(exception, fNeedFileInfo: false).GetFrames();
        if (frames is null)
        {
            yield break;
        }

        var count = 0;
        foreach (var frame in frames)
        {
            var method = frame.GetMethod();
            if (method?.DeclaringType is null)
            {
                continue;
            }

            var type = method.DeclaringType.FullName ?? method.DeclaringType.Name;
            if (type.StartsWith("System.Runtime.CompilerServices", StringComparison.Ordinal) ||
                type.StartsWith("System.Threading", StringComparison.Ordinal))
            {
                continue;
            }

            yield return type + "." + method.Name;
            if (++count == 3)
            {
                yield break;
            }
        }
    }

    private static string Normalize(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        var value = ErrorNormalizer.NormalizePaths(message);
        value = GuidRegex().Replace(value, "<guid>");
        value = HexIdRegex().Replace(value, "<id>");
        value = NumberRegex().Replace(value, "<n>");
        return value.Length > 512 ? value[..512] : value;
    }

    [GeneratedRegex(
        @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
        RegexOptions.CultureInvariant)]
    private static partial Regex GuidRegex();

    [GeneratedRegex(@"\b[0-9a-fA-F]{16,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex HexIdRegex();

    [GeneratedRegex(@"\b\d+\b", RegexOptions.CultureInvariant)]
    private static partial Regex NumberRegex();
}
