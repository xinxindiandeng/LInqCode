using System.Buffers;
using System.IO.Compression;

namespace LinqCode.Runtime.NuGet;

// 解压限流（条目上限 / 总量上限 / 越界检查）与缓存目录的容量统计。
public sealed partial class NuGetCache
{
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
