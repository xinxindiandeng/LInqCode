using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

public static partial class UpdateStartupGuard
{
    // 是否要引导：交互标记、子进程标记、以及「有暂存版本且当前不是它」的判定。
    /// <summary>新进程首帧就绪后调用；只有被守卫拉起的子进程才会真的写标记。</summary>
    public static void MarkInteractive()
    {
        if (!IsChildProcess())
        {
            return;
        }

        var root = Environment.GetEnvironmentVariable(InstallRootVariable);
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(root);

            // 原子写，而不是直接 File.WriteAllText：父进程只看 ready.ok 是否存在就判「已就绪」，
            // 直写会在「文件已创建、内容还在缓冲区」的瞬间被看到；写一半失败（磁盘满 / 被拦截）
            // 更会留下 0 字节半成品，父进程照样判成功。换临时文件 + rename 后，
            // 看得到就一定写得完——这是「存在即就绪」这条契约成立的前提。
            AtomicFile.WriteAllText(
                Path.Combine(root, ReadyFileName),
                Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 写不出标记只会被当作启动失败，不能反过来影响已经起来的界面。
        }
    }

    private static bool IsChildProcess() =>
        string.Equals(Environment.GetEnvironmentVariable(ChildVariable), "1", StringComparison.Ordinal);

    /// <summary>指针里的版本必须比当前进程新才值得试跑；旧指针顺手清掉，避免降级。</summary>
    private static bool ShouldBootstrap(string root, string staged)
    {
        var running = ResolveRunningVersion();
        if (UpdateVersion.TryParse(staged, out var stagedVersion)
            && UpdateVersion.TryParse(running, out var runningVersion))
        {
            if (stagedVersion.CompareTo(runningVersion) > 0)
            {
                return true;
            }

            if (stagedVersion.CompareTo(runningVersion) < 0)
            {
                TryDelete(Path.Combine(root, UpdateInstaller.CurrentPointer));
            }

            return false;
        }

        if (string.Equals(staged, running, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }
}
