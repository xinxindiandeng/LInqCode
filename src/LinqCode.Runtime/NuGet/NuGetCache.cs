using System.Buffers;
using System.IO.Compression;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

/// <summary>本地包缓存：解压 nupkg、按目标框架挑选可直接编译的程序集。</summary>
public sealed partial class NuGetCache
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

}
