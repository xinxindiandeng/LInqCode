using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lp.Runtime.Storage;

/// <summary>临时文件 + 原子替换；同进程内按路径串行，避免并发写出半文件。</summary>
internal static class AtomicFile
{
    /// <summary>
    /// 按路径分桶的写锁。用固定数量的桶，而不是「每个路径一个锁对象」——
    /// 后者会为每个写过的完整路径永久保留一个条目（恢复快照、设置、连接仓库……），
    /// 路径随会话累积就是慢性内存泄漏。分桶的代价只是不同路径偶尔共用一把锁。
    /// </summary>
    private static readonly object[] Locks = CreateLocks(BucketCount);

    private const int BucketCount = 64;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
    };

    public static void WriteAllText(string path, string content)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        lock (LockFor(fullPath))
        {
            var temp = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, content);
                MoveWithRetry(temp, fullPath);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }
    }

    /// <summary>损坏文件改名为 .bad-时间-原因；失败时不阻塞启动。</summary>
    public static bool Backup(string path, string reason)
    {
        try
        {
            var backup = path + ".bad-" + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + reason;
            File.Move(path, backup, overwrite: true);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static object[] CreateLocks(int count)
    {
        var buckets = new object[count];
        for (var index = 0; index < count; index++)
        {
            buckets[index] = new object();
        }

        return buckets;
    }

    private static object LockFor(string fullPath) =>
        Locks[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(fullPath) % (uint)Locks.Length];

    private static void MoveWithRetry(string source, string destination)
    {
        const int attempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < attempts)
            {
                Thread.Sleep(10 * attempt);
            }
        }
    }
}
