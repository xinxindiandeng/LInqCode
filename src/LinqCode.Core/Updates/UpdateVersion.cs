using System.Globalization;

namespace LinqCode.Core.Updates;

/// <summary>
/// 清单里用到的版本号（SemVer 子集：主.次.修 + 可选预发布段 + 可选构建元数据）。
/// </summary>
/// <remarks>
/// 只做「比较」需要的那部分：预发布段按点分段比较，纯数字段按数值、
/// 否则按序号（ASCII）比较；构建元数据（<c>+sha</c>）不参与比较，与 SemVer 2.0.0 一致。
/// </remarks>
public readonly record struct UpdateVersion(int Major, int Minor, int Patch, string? Prerelease)
    : IComparable<UpdateVersion>
{
    /// <summary>解析版本号；接受 <c>1.2.3</c>、<c>1.2.3-beta.1</c>、<c>1.2.3+build.5</c>。</summary>
    public static bool TryParse(string? text, out UpdateVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();

        // 构建元数据不参与比较，直接丢掉。
        var plus = value.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            value = value[..plus];
        }

        string? prerelease = null;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            prerelease = value[(dash + 1)..];
            value = value[..dash];
            if (prerelease.Length == 0)
            {
                return false;
            }

            foreach (var segment in prerelease.Split('.'))
            {
                if (!IsValidPrereleaseIdentifier(segment))
                {
                    return false;
                }
            }
        }

        var parts = value.Split('.');
        if (parts.Length is < 1 or > 3)
        {
            return false;
        }

        if (!TryParseNumber(parts[0], out var major))
        {
            return false;
        }

        var minor = 0;
        var patch = 0;
        if (parts.Length > 1 && !TryParseNumber(parts[1], out minor))
        {
            return false;
        }

        if (parts.Length > 2 && !TryParseNumber(parts[2], out patch))
        {
            return false;
        }

        version = new UpdateVersion(major, minor, patch, prerelease);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(UpdateVersion other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
        {
            return result;
        }

        result = Patch.CompareTo(other.Patch);
        if (result != 0)
        {
            return result;
        }

        // 预发布版本低于同号正式版：1.0.0-beta < 1.0.0
        if (Prerelease is null && other.Prerelease is null)
        {
            return 0;
        }

        if (Prerelease is null)
        {
            return 1;
        }

        if (other.Prerelease is null)
        {
            return -1;
        }

        return ComparePrerelease(Prerelease, other.Prerelease);
    }

    /// <summary>大于比较。</summary>
    public static bool operator >(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) > 0;

    /// <summary>小于比较。</summary>
    public static bool operator <(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) < 0;

    /// <summary>大于等于比较。</summary>
    public static bool operator >=(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) >= 0;

    /// <summary>小于等于比较。</summary>
    public static bool operator <=(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) <= 0;

    /// <inheritdoc />
    public override string ToString() =>
        Prerelease is null
            ? string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}")
            : string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}-{Prerelease}");

    private static bool TryParseNumber(string text, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        // SemVer 2.0.0：数字标识符禁止前导零（"0" 本身合法，"01" 非法）。
        if (text.Length > 1 && text[0] == '0')
        {
            return false;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>预发布标识符只能含 ASCII 字母数字与连字符；纯数字段同样禁止前导零。</summary>
    private static bool IsValidPrereleaseIdentifier(string segment)
    {
        if (segment.Length == 0)
        {
            return false;
        }

        var allDigits = true;
        foreach (var c in segment)
        {
            var isDigit = c is >= '0' and <= '9';
            var isLetter = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');
            if (!isDigit && !isLetter && c != '-')
            {
                return false;
            }

            allDigits &= isDigit;
        }

        return !allDigits || segment.Length == 1 || segment[0] != '0';
    }

    private static int ComparePrerelease(string left, string right)
    {
        var leftParts = left.Split('.');
        var rightParts = right.Split('.');
        var length = Math.Min(leftParts.Length, rightParts.Length);
        for (var index = 0; index < length; index++)
        {
            var a = leftParts[index];
            var b = rightParts[index];
            var aIsNumber = int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var aNumber);
            var bIsNumber = int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var bNumber);

            // 数字段永远低于字母段（SemVer：1.0.0-alpha.1 < 1.0.0-alpha.beta）。
            if (aIsNumber && !bIsNumber)
            {
                return -1;
            }

            if (!aIsNumber && bIsNumber)
            {
                return 1;
            }

            var result = aIsNumber
                ? aNumber.CompareTo(bNumber)
                : string.CompareOrdinal(a, b);
            if (result != 0)
            {
                return result;
            }
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }
}
