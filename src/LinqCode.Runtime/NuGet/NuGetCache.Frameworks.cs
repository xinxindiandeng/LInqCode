using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

// 目标框架挑选：lib/ 优先于 ref/，按兼容版本排序取最合适目录。
public sealed partial class NuGetCache
{
    public IReadOnlyList<string> GetReferencePaths(PackageRef package, string targetFramework = "net10.0")
    {
        if (!TryGet(package, out var directory))
        {
            return [];
        }

        // 隔离执行需要可加载的实现程序集；ref/ 只能编译，优先 lib/，仅在包不提供实现时回退。
        var folder = SelectFrameworkFolder(Path.Combine(directory, "lib"), targetFramework)
            ?? SelectFrameworkFolder(Path.Combine(directory, "ref"), targetFramework);

        return folder is null
            ? []
            : Directory.GetFiles(folder, "*.dll", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
    }

    private static string? SelectFrameworkFolder(string parent, string targetFramework)
    {
        if (!Directory.Exists(parent))
        {
            return null;
        }

        return Directory.GetDirectories(parent)
            .Select(path => (Path: path, Name: Path.GetFileName(path), Rank: RankFramework(Path.GetFileName(path), targetFramework)))
            .Where(candidate => candidate.Rank >= 0)
            .OrderByDescending(candidate => candidate.Rank)
            .ThenBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
            .Select(candidate => candidate.Path)
            .FirstOrDefault();
    }

    private static int RankFramework(string folder, string targetFramework)
    {
        var name = folder.ToLowerInvariant();
        var target = ParseFramework(targetFramework);

        if (name.StartsWith("netstandard", StringComparison.Ordinal))
        {
            return ParseVersion(name["netstandard".Length..]) is { } version && version.Major <= 2
                ? 200 + (version.Major * 10) + version.Minor
                : -1;
        }

        if (name.StartsWith("netcoreapp", StringComparison.Ordinal))
        {
            return ParseVersion(name["netcoreapp".Length..]) is { } version && version.Major <= 3
                ? 300 + (version.Major * 10) + version.Minor
                : -1;
        }

        if (name.StartsWith("net", StringComparison.Ordinal))
        {
            var version = ParseVersion(name[3..]);
            if (version is not { } value || target is not { } expected)
            {
                return -1;
            }

            var compatible = value.Major < expected.Major
                || (value.Major == expected.Major && value.Minor <= expected.Minor);
            return compatible ? 1000 + (value.Major * 10) + value.Minor : -1;
        }

        return -1;
    }

    private static (int Major, int Minor)? ParseFramework(string text)
    {
        var version = ParseVersion(text.StartsWith("net", StringComparison.OrdinalIgnoreCase) ? text[3..] : text);
        return version is null ? null : (version.Value.Major, version.Value.Minor);
    }

    private static (int Major, int Minor)? ParseVersion(string text)
    {
        // net48 这类旧写法按 4.8 解释；net10.0 走常规点分。
        if (text.Length == 0 || !char.IsDigit(text[0]))
        {
            return null;
        }

        var dot = text.IndexOf('.');
        if (dot < 0)
        {
            return text.Length == 2 && char.IsDigit(text[1])
                ? (text[0] - '0', text[1] - '0')
                : null;
        }

        return int.TryParse(text[..dot], out var major) && int.TryParse(text[(dot + 1)..], out var minor)
            ? (major, minor)
            : null;
    }
}
