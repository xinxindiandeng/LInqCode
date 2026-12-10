using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

public sealed class NuGetRestoreException : Exception
{
    public NuGetRestoreException(string message)
        : base(message)
    {
    }

    public NuGetRestoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// 这个源给不了这个包（404 / 连不上 / 超时 / 5xx）：调用方应换下一个源，而不是宣告还原失败。
/// </summary>
/// <remarks>
/// 刻意不继承 <see cref="NuGetRestoreException"/>：那条路径代表「真的失败了」，
/// 而这里只是「这个源不提供」。混在一起会让多源回落变成「捕获所有失败继续试」，
/// 连哈希不匹配这种必须中止的安全失败也会被吞掉。
/// <para>
/// 连接失败也算「给不了」：配在 <c>NuGet.config</c> 里的镜像可能已经下线或被防火墙挡住，
/// 此时应当继续试下一个源 —— 回落后仍然要过哈希校验，所以放宽这一层不会降低安全性。
/// </para>
/// </remarks>
internal sealed class SourceUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>semver 子集比较：数字段逐位比较，稳定版高于预发布版。</summary>
internal sealed class NuGetVersionComparer : IComparer<string>
{
    public static readonly NuGetVersionComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var left = Parse(x);
        var right = Parse(y);

        for (var i = 0; i < Math.Max(left.Core.Length, right.Core.Length); i++)
        {
            var l = i < left.Core.Length ? left.Core[i] : 0;
            var r = i < right.Core.Length ? right.Core[i] : 0;
            if (l != r)
            {
                return l.CompareTo(r);
            }
        }

        if (left.Pre is null)
        {
            return right.Pre is null ? 0 : 1;
        }

        if (right.Pre is null)
        {
            return -1;
        }

        var leftParts = left.Pre.Split('.');
        var rightParts = right.Pre.Split('.');
        for (var i = 0; i < Math.Max(leftParts.Length, rightParts.Length); i++)
        {
            if (i >= leftParts.Length)
            {
                return -1;
            }

            if (i >= rightParts.Length)
            {
                return 1;
            }

            var lp = leftParts[i];
            var rp = rightParts[i];
            var ln = int.TryParse(lp, out var lnValue);
            var rn = int.TryParse(rp, out var rnValue);
            var result = (ln, rn) switch
            {
                (true, true) => lnValue.CompareTo(rnValue),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.Compare(lp, rp, StringComparison.OrdinalIgnoreCase),
            };

            if (result != 0)
            {
                return result;
            }
        }

        return 0;
    }

    private static (int[] Core, string? Pre) Parse(string version)
    {
        var text = version.Trim();
        var plus = text.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            text = text[..plus];
        }

        var dash = text.IndexOf('-', StringComparison.Ordinal);
        var pre = dash >= 0 ? text[(dash + 1)..] : null;
        var coreText = dash >= 0 ? text[..dash] : text;
        var core = coreText.Split('.').Select(part => int.TryParse(part, out var value) ? value : 0).ToArray();
        return (core, pre);
    }
}
