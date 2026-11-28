namespace LinqCode.Runtime.Compilation;

/// <summary>按时间与容量回收编译缓存；保留最近若干次编译，避免删掉正在复用的产物。</summary>
internal static class CompileCachePruner
{
    internal static readonly TimeSpan DefaultMaxAge = TimeSpan.FromDays(30);
    internal const long DefaultMaxBytes = 256L * 1024 * 1024;
    internal const int DefaultKeepRecent = 200;

    public static int Prune(string root) =>
        Prune(root, DefaultMaxAge, DefaultMaxBytes, DefaultKeepRecent);

    internal static int Prune(string root, TimeSpan maxAge, long maxBytes, int keepRecent)
    {
        if (!Directory.Exists(root))
        {
            return 0;
        }

        var entries = new List<CacheEntry>();
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            try
            {
                var assemblyPath = Path.Combine(directory, "query.dll");
                DateTime lastWrite;
                long size;
                if (File.Exists(assemblyPath))
                {
                    var file = new FileInfo(assemblyPath);
                    lastWrite = file.LastWriteTimeUtc;
                    size = file.Length;
                }
                else
                {
                    lastWrite = Directory.GetLastWriteTimeUtc(directory);
                    size = 0;
                }

                entries.Add(new CacheEntry(directory, lastWrite, size));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 目录正在被其它进程改写，下次再处理。
            }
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

            if (TryDeleteDirectory(entry.Path))
            {
                deleted++;
            }
        }

        return deleted;
    }

    private static bool TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 产物可能正被加载，保留即可。
            return false;
        }
    }

    private readonly record struct CacheEntry(string Path, DateTime LastWrite, long Size);
}
