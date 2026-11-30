using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LinqCode.Abstractions.Storage;

/// <summary>
/// 临时文件 + 原子替换。放在抽象层是因为「写设置 / 写记忆 / 写会话」这类需求横跨
/// Runtime 与 AI 两个工程：工具留在 Runtime 的 internal 里，AI 只能各写一份固定 .tmp，
/// 两个进程同时写就互相踩（详见架构审计 R4）。
/// </summary>
public static class AtomicFile
{
    /// <summary>
    /// 按路径分桶的闸门，**读写共用**。用固定数量的桶，而不是「每个路径一个锁对象」——
    /// 后者会为每个写过的完整路径永久保留一个条目（恢复快照、设置、连接仓库……），
    /// 路径随会话累积就是慢性内存泄漏。分桶的代价只是不同路径偶尔共用一把闸门。
    /// </summary>
    /// <remarks>
    /// 读者也要过闸门：同一进程里读句柄会挡住 <c>Move</c> 的替换（<c>MoveFile</c> 报
    /// <c>ACCESS_DENIED</c>），只靠写侧重试是治标 —— 读者高频轮询时重试预算总有耗光的时候。
    /// 实测：8 写者无读者 5/5 轮零失败；加上 4 个连续轮询的读者后 10 轮里红 6 轮。
    /// </remarks>
    private static readonly SemaphoreSlim[] Gates = CreateGates(BucketCount);

    private const int BucketCount = 64;

    /// <summary>全仓统一的 JSON 落盘口径（缩进、容忍尾逗号、注释跳过、集合合并而非覆盖）。</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
    };

    /// <summary>同步原子写；用于启动路径与必须在锁内完成的写（崩溃日志、设置迁移）。</summary>
    public static void WriteAllText(string path, string content)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        var gate = GateFor(fullPath);
        gate.Wait();
        try
        {
            var temp = CreateTempPath(fullPath);
            try
            {
                File.WriteAllText(temp, content);
                MoveWithRetry(temp, fullPath);
            }
            finally
            {
                DeleteQuietly(temp);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 异步原子写。临时名本身带 GUID，所以「写临时文件」这一步可以完全并发；
    /// 路径闸门只包住最后的 <c>Move</c> —— 那一段是排他的。
    /// </summary>
    /// <remarks>
    /// 之前这里刻意不取桶锁，理由是「锁只是减少 Move 的重试次数」。这个判断在**多进程**下成立，
    /// 在**同进程多写者**下不成立：进程内的写者没有进程边界帮着排队，会互相把重试预算耗光。
    /// CI 上的实测是 8 个并发写者把 10 次退避（约 450 ms）跑满后仍抛
    /// <see cref="UnauthorizedAccessException"/>（本地快盘 + 少核调度时恰好不出现，所以一直是隐性抖动）。
    /// 锁内没有 await，不会被同步上下文挡住，与同步版 <see cref="WriteAllText"/> 的口径也就一致了。
    /// </remarks>
    public static async Task WriteAllTextAsync(
        string path,
        string content,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        var temp = CreateTempPath(fullPath);
        try
        {
            await File.WriteAllTextAsync(temp, content, cancellationToken).ConfigureAwait(false);
            var gate = GateFor(fullPath);
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                MoveWithRetry(temp, fullPath);
            }
            finally
            {
                gate.Release();
            }
        }
        finally
        {
            DeleteQuietly(temp);
        }
    }

    /// <summary>
    /// 读者共享模式，与 NuGet.Client 的 <c>FileUtility.FileSharePermissions</c> 一致。
    /// </summary>
    /// <remarks>
    /// <c>File.ReadAllText</c> 用 <c>FileShare.Read</c>（不含 Delete），而 <see cref="WriteAllText"/>
    /// 的 <c>Move(overwrite: true)</c> 走 <c>MoveFileEx(REPLACE_EXISTING)</c>，要求目标可被删除 ——
    /// 两边互斥，读者恰好持有句柄时替换被拒，这才是重试的来源。
    /// 放宽到 <c>ReadWrite | Delete</c> 后，同样的重试预算下冲突次数从 61 降到 21（探针实测），
    /// 5 次预算也从「偶发抛异常」变为零失败。Lucene.Net 为同一目的刻意在 Windows 上偏离 Java 上游。
    /// </remarks>
    private const FileShare ReaderShare = FileShare.ReadWrite | FileShare.Delete;

    /// <summary>
    /// 以「不与原子替换互斥」的共享模式读文本。凡是读「本进程也会用 <see cref="WriteAllText"/>
    /// 改写」的文件，都该走这里而不是 <c>File.ReadAllText</c>；只读外部文件（插件清单、语言资源）不必。
    /// </summary>
    /// <exception cref="FileNotFoundException">路径不存在，与 <c>File.ReadAllText</c> 一致。</exception>
    public static string ReadAllText(string path)
    {
        var gate = GateFor(Path.GetFullPath(path));
        gate.Wait();
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                ReaderShare,
                bufferSize: 4096,
                FileOptions.SequentialScan);
            // 显式给编码才能保留 File.ReadAllText 的 BOM 检测语义。
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc cref="ReadAllText"/>
    /// <remarks>
    /// 这里刻意用同步 <c>using</c> 而不是 <c>await using</c>：
    /// <list type="bullet">
    /// <item><c>await using var stream = x.ConfigureAwait(false)</c> 编译不过（CS1503）——
    /// 配置后的变量类型是 <c>ConfiguredAsyncDisposable</c>，不再是 <c>Stream</c>，后续读不了。</item>
    /// <item>改成 <c>await using var stream = ...</c> 能编译，但释放路径会重新捕获调用方同步上下文：
    /// 服务层常在 UI 线程调用本方法，调用点一旦用 <c>.Result</c>/<c>.Wait()</c> 阻塞就会死锁
    /// （与 <c>--shot</c> 那次卡死同类，见架构审计 §5.2）。</item>
    /// <item>而且真要异步释放也没有对象：只读句柄没有待刷缓冲，且下面 <see cref="StreamReader"/>
    /// 释放时已关了流，异步释放一律同步完成。</item>
    /// </list>
    /// 关一个只读句柄没有可阻塞的点，同步 <c>using</c> 既省一次续体调度，也把捕获面清零。
    /// </remarks>
    public static async Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
    {
        var gate = GateFor(Path.GetFullPath(path));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                ReaderShare,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>损坏文件改名为 .bad-时间-原因；失败时不阻塞启动。</summary>
    public static bool Backup(string path, string reason)
    {
        try
        {
            var backup = path
                + ".bad-"
                + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture)
                + "-"
                + reason;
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

    /// <summary>GUID 后缀：并发写同一目标时各自的临时文件互不干扰。</summary>
    private static string CreateTempPath(string fullPath) =>
        fullPath + ".tmp-" + Guid.NewGuid().ToString("N");

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 残留临时文件不影响正确性：下次写入用新 GUID，用户侧不可见。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static SemaphoreSlim[] CreateGates(int count)
    {
        var buckets = new SemaphoreSlim[count];
        for (var index = 0; index < count; index++)
        {
            buckets[index] = new SemaphoreSlim(1, 1);
        }

        return buckets;
    }

    /// <summary>
    /// 桶号对大小写不敏感：Windows 上 <c>A.json</c> 与 <c>a.json</c> 是同一个文件，必须同桶。
    /// Unix 上它们是两个文件，共用一把闸门只是偶尔多等一次，不影响正确性。
    /// </summary>
    private static SemaphoreSlim GateFor(string fullPath) =>
        Gates[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(fullPath) % (uint)Gates.Length];

    private static void MoveWithRetry(string source, string destination)
    {
        // 退避总时长约 0.5 s：多进程 + 读者共享打开时，Windows 的替换最长会等到对方关闭句柄。
        const int attempts = 10;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < attempts && IsTransientReplaceFailure(ex))
            {
                Thread.Sleep(10 * attempt);
            }
        }
    }

    // Windows 的「目标被别的句柄占着」错误码：拒绝访问 / 共享冲突 / 锁冲突。
    private const int ErrorAccessDenied = unchecked((int)0x80070005);
    private const int ErrorSharingViolation = unchecked((int)0x80070020);
    private const int ErrorLockViolation = unchecked((int)0x80070021);

    /// <summary>
    /// 只对「别的句柄占着目标」重试。磁盘满、路径过长同样是 <see cref="IOException"/>，
    /// 重试只会把失败延后 0.5 秒并盖住真正原因。
    /// </summary>
    /// <remarks>
    /// 口径取自 dotnet/sdk 的 <c>FileAccessRetrier.RetryOnMoveAccessFailure</c>（按 HResult 0x80070005 过滤，
    /// 注释点名是索引器造成的瞬时拒绝）。探针实测 268 次瞬态失败**全部**是 0x80070005，
    /// 另两个错误码是防御性收录：文件系统在不同路径（删除、直接打开流）下会报共享/锁冲突。
    /// </remarks>
    private static bool IsTransientReplaceFailure(Exception exception) =>
        (exception is IOException or UnauthorizedAccessException)
        && exception.HResult is ErrorAccessDenied or ErrorSharingViolation or ErrorLockViolation;
}
