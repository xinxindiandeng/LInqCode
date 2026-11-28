using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

/// <summary>解析 <c>#r "nuget:..."</c>、<c>#:package Id@Version</c> 与 <c>Id,Version</c> 形式的包引用。</summary>
public static class PackageReferenceParser
{
    private const string NuGetScheme = "nuget:";
    private const string PackageDirective = "#:package";

    public static PackageRef Parse(string directive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directive);
        return TryParse(directive, out var reference)
            ? reference
            : throw new FormatException($"无法识别的包引用：{directive}");
    }

    public static bool TryParse(string? directive, out PackageRef reference)
    {
        reference = null!;
        if (string.IsNullOrWhiteSpace(directive))
        {
            return false;
        }

        var text = directive.Trim();
        if (text.StartsWith(PackageDirective, StringComparison.OrdinalIgnoreCase))
        {
            text = text[PackageDirective.Length..].Trim();
        }
        else if (text.StartsWith("#r", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..].Trim().Trim('"', '\'').Trim();
            if (!text.StartsWith(NuGetScheme, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            text = text[NuGetScheme.Length..].Trim();
        }
        else if (text.StartsWith(NuGetScheme, StringComparison.OrdinalIgnoreCase))
        {
            text = text[NuGetScheme.Length..].Trim();
        }

        text = text.Trim('"', '\'').Trim();
        if (text.Length == 0)
        {
            return false;
        }

        var split = FindSeparator(text);
        var id = (split < 0 ? text : text[..split]).Trim();
        var version = split < 0 ? string.Empty : text[(split + 1)..].Trim();

        if (!IsValidId(id) || !IsValidVersion(version))
        {
            return false;
        }

        reference = new PackageRef(id, version);
        return true;
    }

    private static int FindSeparator(string text)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '[' or '(':
                    depth++;
                    break;
                case ']' or ')':
                    depth = Math.Max(0, depth - 1);
                    break;
                case '@' or '/' when depth == 0:
                    return i;
                case ',' when depth == 0:
                    return i;
            }
        }

        return -1;
    }

    private static bool IsValidId(string id)
    {
        if (id.Length == 0)
        {
            return false;
        }

        foreach (var ch in id)
        {
            if (!char.IsLetterOrDigit(ch) && ch != '.' && ch != '_' && ch != '-')
            {
                return false;
            }
        }

        return !id.Contains("..", StringComparison.Ordinal);
    }

    private static bool IsValidVersion(string version)
    {
        if (version.Length == 0)
        {
            return true;
        }

        foreach (var ch in version)
        {
            if (!char.IsLetterOrDigit(ch) && ch is not ('.' or '-' or '+' or '*' or '[' or ']' or '(' or ')' or ',' or ' '))
            {
                return false;
            }
        }

        return true;
    }
}
