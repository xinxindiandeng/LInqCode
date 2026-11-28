using System.IO.Compression;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

/// <summary>本地包缓存：解压 nupkg、按目标框架挑选可直接编译的程序集。</summary>
public sealed class NuGetCache
{
    private const string MarkerFileName = ".lp-complete";

    private readonly string _root;

    /// <summary>安装/删除的进程内串行锁：多个文档同时还原同一包时不能互删目标目录。</summary>
    private readonly object _gate = new();

    public NuGetCache(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
    }

    public string Root => _root;

    public string GetPackageDirectory(PackageRef package) =>
        Path.Combine(
            _root,
            SanitizeSegment(package.Id.ToLowerInvariant()),
            SanitizeSegment(package.Version.ToLowerInvariant()));

    public bool TryGet(PackageRef package, out string directory)
    {
        directory = GetPackageDirectory(package);
        return package.Version.Length > 0
            && Directory.Exists(directory)
            && File.Exists(Path.Combine(directory, MarkerFileName));
    }

    /// <summary>解压 nupkg 到缓存目录，返回包目录。已缓存时直接返回现有目录。</summary>
    public string Put(PackageRef package, string nupkgPath)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(nupkgPath);
        if (package.Version.Length == 0)
        {
            throw new ArgumentException("写入缓存前必须确定包版本。", nameof(package));
        }

        var destination = GetPackageDirectory(package);
        if (TryGet(package, out _))
        {
            return destination;
        }

        var staging = destination + ".extract-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            ExtractSafely(nupkgPath, staging);
            File.WriteAllText(Path.Combine(staging, MarkerFileName), package.ToString());
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            // ponytail: 只在安装这一步串行化；解压仍并行。上限是「仅限本进程」，
            // 跨进程同时还原同一包仍可能互删，升级路径是给目标目录加文件锁。
            lock (_gate)
            {
                if (TryGet(package, out _))
                {
                    // 另一个线程已经装好：直接用它的结果，不要删掉正在被别人读取的目录。
                    return destination;
                }

                if (Directory.Exists(destination))
                {
                    // 走到这里说明残留目录没有完成标记，删掉重建是安全的。
                    Directory.Delete(destination, recursive: true);
                }

                Directory.Move(staging, destination);
            }
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }

        return destination;
    }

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

    /// <summary>删除缓存中的包，返回是否真的删除了内容。</summary>
    public bool Remove(PackageRef package)
    {
        ArgumentNullException.ThrowIfNull(package);
        lock (_gate)
        {
            if (!TryGet(package, out var directory))
            {
                return false;
            }

            Directory.Delete(directory, recursive: true);
            return true;
        }
    }

    /// <summary>列出缓存里已完成的包，按包名与版本排序。</summary>
    public IReadOnlyList<PackageRef> ListPackages()
    {
        if (!Directory.Exists(_root))
        {
            return [];
        }

        var packages = new List<PackageRef>();
        foreach (var idDirectory in Directory.GetDirectories(_root))
        {
            var id = Path.GetFileName(idDirectory);
            if (id.StartsWith('.'))
            {
                continue;
            }

            foreach (var versionDirectory in Directory.GetDirectories(idDirectory))
            {
                if (!File.Exists(Path.Combine(versionDirectory, MarkerFileName)))
                {
                    continue;
                }

                packages.Add(new PackageRef(id, Path.GetFileName(versionDirectory)));
            }
        }

        return packages
            .OrderBy(package => package.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(package => package.Version, NuGetVersionComparer.Instance)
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

    private static void ExtractSafely(string nupkgPath, string destination)
    {
        using var archive = ZipFile.OpenRead(nupkgPath);
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"包内条目越界：{entry.FullName}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static string SanitizeSegment(string segment)
    {
        // "." 与 ".." 只含允许字符，却能改变拼接结果，必须单独拒绝。
        if (segment is "." or "..")
        {
            throw new ArgumentException($"包标识或版本不能是路径片段“{segment}”。");
        }

        foreach (var ch in segment)
        {
            var allowed = (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch is '.' or '_' or '-';
            if (!allowed)
            {
                throw new ArgumentException($"包标识或版本包含非法路径字符：{segment}");
            }
        }

        return segment;
    }
}
