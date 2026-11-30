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
