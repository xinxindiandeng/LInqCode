using System.Buffers;
using System.IO.Compression;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

/// <summary>本地包缓存：解压 nupkg、按目标框架挑选可直接编译的程序集。</summary>
public sealed class NuGetCache
{
    private const string MarkerFileName = ".lp-complete";

    /// <summary>单个条目解压后的上限。NuGet 包里最大的通常是 xml 文档或资源程序集，64 MB 已很宽松。</summary>
    private const long MaxEntryBytes = 64L * 1024 * 1024;

    /// <summary>整包解压后的总量上限。正常包在几十 MB 量级，512 MB 只拦压缩炸弹。</summary>
    private const long MaxExtractedBytes = 512L * 1024 * 1024;

    /// <summary>缓存回收：超过 30 天没装过的包可以直接删。</summary>
    internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>缓存总容量上限；超出时从最旧的包开始删。</summary>
    internal const long MaxCacheBytes = 1024L * 1024 * 1024;

    /// <summary>无论容量如何，最近安装的这些包保留（避免删掉正在被引用的版本）。</summary>
    internal const int KeepRecent = 50;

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
                // 装完顺手回收；不在每次启动扫描，避免常驻磁盘遍历。
                Prune(MaxAge, MaxCacheBytes, KeepRecent);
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

    /// <summary>按最后使用时间回收缓存，返回删除的包数。</summary>
    /// <remarks>
    /// ponytail: 只在本进程安装成功后触发，跨进程并发时删不掉就留到下次；
    /// 上限是「其他进程正在读的包本进程看不到锁」，升级路径是给包目录加共享锁。
    /// </remarks>
    internal int Prune(TimeSpan maxAge, long maxBytes, int keepRecent)
    {
        if (!Directory.Exists(_root))
        {
            return 0;
        }

        var entries = new List<(string Path, DateTime LastWrite, long Size)>();
        try
        {
            foreach (var idDirectory in Directory.GetDirectories(_root))
            {
                if (Path.GetFileName(idDirectory).StartsWith('.'))
                {
                    continue;
                }

                foreach (var versionDirectory in Directory.GetDirectories(idDirectory))
                {
                    var marker = Path.Combine(versionDirectory, MarkerFileName);
                    if (!File.Exists(marker))
                    {
                        // 没装完的残留目录，下次 Put 会覆盖重建。
                        continue;
                    }

                    entries.Add((versionDirectory, File.GetLastWriteTimeUtc(marker), DirectorySize(versionDirectory)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 扫描被外部进程打断：已收集的照常回收，剩下的下次再处理。
        }

        entries.Sort((left, right) => right.LastWrite.CompareTo(left.LastWrite));

        var now = DateTime.UtcNow;
        long totalBytes = 0;
        var deleted = 0;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var stale = now - entry.LastWrite > maxAge;
            var overCapacity = index >= keepRecent && totalBytes + entry.Size > maxBytes;
            if (!stale && !overCapacity)
            {
                totalBytes += entry.Size;
                continue;
            }

            try
            {
                Directory.Delete(entry.Path, recursive: true);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 包的程序集可能正被加载，保留即可。
            }
        }

        return deleted;
    }

    private static long DirectorySize(string directory)
    {
        long size = 0;
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                size += new FileInfo(file).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 文件刚被删掉，跳过它。
            }
        }

        return size;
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

        // 第一趟只读中央目录、不写盘。zip bomb 在目录里就声明几 GB，
        // 这一轮能在落地任何字节之前拒掉；只靠「解压后看文件大小」等于先把磁盘写满再报错。
        var files = new List<ZipArchiveEntry>(archive.Entries.Count);
        long declared = 0;
        foreach (var entry in archive.Entries)
        {
            if (IsDirectoryEntry(entry))
            {
                continue;
            }

            if (entry.Length > MaxEntryBytes)
            {
                throw new InvalidDataException(
                    $"包内条目过大：{entry.FullName}（{FormatBytes(entry.Length)}，上限 {FormatBytes(MaxEntryBytes)}）");
            }

            declared += entry.Length;
            if (declared > MaxExtractedBytes)
            {
                throw new InvalidDataException(
                    $"包解压后总量超过上限（{FormatBytes(MaxExtractedBytes)}），拒绝解压：{nupkgPath}");
            }

            files.Add(entry);
        }

        // 第二趟才写盘。中央目录里的 Length 可以伪造（声明 1 KB、实际吐 1 GB），
        // 所以解压时按「实际读出的字节数」再限一次，超了立刻中止。
        long written = 0;
        foreach (var entry in files)
        {
            var target = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"包内条目越界：{entry.FullName}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            written += ExtractEntry(entry, target, MaxExtractedBytes - written);
        }
    }

    /// <summary>解压单个条目并返回实际写出的字节数；超出上限时中止并抛异常。</summary>
    private static long ExtractEntry(ZipArchiveEntry entry, string target, long remainingBudget)
    {
        using var source = entry.Open();
        using var sink = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920);
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > MaxEntryBytes || total > remainingBudget)
                {
                    throw new InvalidDataException(
                        $"包内条目超出解压上限：{entry.FullName}（已写出 {FormatBytes(total)}）");
                }

                sink.Write(buffer, 0, read);
            }

            return total;
        }
        finally
        {
            // 池化缓冲必须还回去：一个包常有上千条目，每次新分配 80 KB 会造成大量 LOH 压力。
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool IsDirectoryEntry(ZipArchiveEntry entry) =>
        entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');

    private static string FormatBytes(long bytes) =>
        bytes >= 1024L * 1024 * 1024
            ? $"{bytes / (1024d * 1024 * 1024):0.#} GB"
            : $"{bytes / (1024d * 1024):0.#} MB";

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
