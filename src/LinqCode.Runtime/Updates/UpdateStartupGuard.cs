using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

/// <summary>启动守卫的处置结果。</summary>
public enum StartupRollbackOutcome
{
    /// <summary>没有待验证的新版本，按正常流程启动。</summary>
    None,

    /// <summary>新版本已拉起并确认可交互，当前进程应退出。</summary>
    Launched,

    /// <summary>新版本连续启动失败，指针已回退；当前进程应继续按旧版本启动。</summary>
    RolledBack,
}

/// <summary>启动守卫结果；<see cref="FailedVersion"/> 仅在回滚时有值。</summary>
public readonly record struct StartupRollbackResult(StartupRollbackOutcome Outcome, string? FailedVersion = null)
{
    /// <summary>无需特殊处理。</summary>
    public static StartupRollbackResult None => new(StartupRollbackOutcome.None);
}

/// <summary>
/// 启动失败自动回滚：把「当前指针里的新版本」拉起来，等它报告可交互；
/// 连续两次失败就退回 <c>previous.txt</c>，避免新版本炸了之后用户没法启动。
/// </summary>
/// <remarks>
/// <para>
/// 这里不引入独立启动器进程：安装目录里的旧版本本身就在跑，先由它试跑暂存的新版本
/// （<c>versions/&lt;ver&gt;/LinqCode.exe</c>），成功就退出、让新版本接管，失败就原地回滚。
/// </para>
/// <para>
/// 新版本启动到首帧后调用 <see cref="MarkInteractive"/> 写就绪标记；用户直接双击进入的新版本
/// 也可自行写标记（只认 <c>LINQCODE_BOOTSTRAP_CHILD=1</c> 的子进程，避免普通启动污染状态）。
/// </para>
/// </remarks>
public static partial class UpdateStartupGuard
{
    /// <summary>标记「本次进程是被启动守卫拉起的子进程」。</summary>
    public const string ChildVariable = "LINQCODE_BOOTSTRAP_CHILD";

    /// <summary>把更新根目录传给子进程，用来写就绪标记。</summary>
    public const string InstallRootVariable = "LINQCODE_UPDATE_ROOT";

    /// <summary>子进程可交互后写的标记文件。</summary>
    public const string ReadyFileName = "ready.ok";

    /// <summary>回滚提示文件；下一次启动读取后删除。</summary>
    public const string NoticeFileName = "rollback-notice.txt";

    /// <summary>同一版本最多尝试次数；超过即回滚。</summary>
    public const int MaxAttempts = 2;

    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// 尝试交接给暂存的新版本。
    /// </summary>
    /// <param name="installRoot">更新根目录（<see cref="UpdateOptions.InstallRoot"/>）。</param>
    /// <param name="log">可选诊断回调；不传则静默。</param>
    public static StartupRollbackResult TryRunStagedVersion(string installRoot, Action<string>? log = null)
    {
        if (IsChildProcess())
        {
            return StartupRollbackResult.None;
        }

        var root = Path.GetFullPath(installRoot);
        var staged = UpdateInstaller.ReadPointer(root, UpdateInstaller.CurrentPointer);
        if (string.IsNullOrWhiteSpace(staged) || !ShouldBootstrap(root, staged))
        {
            return StartupRollbackResult.None;
        }

        var versionDirectory = Path.Combine(root, "versions", staged);
        var executable = FindExecutable(versionDirectory);
        if (executable is null)
        {
            // 暂存被截断（磁盘满 / 杀毒隔离）：不必白等两次，直接回滚。
            Rollback(root, staged, deleteDirectory: true);
            log?.Invoke($"暂存版本 {staged} 缺少可执行文件，已回滚。");
            return new StartupRollbackResult(StartupRollbackOutcome.RolledBack, staged);
        }

        var readyPath = Path.Combine(root, ReadyFileName);
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            TryDelete(readyPath);
            using var child = StartChild(executable, root, log);
            if (child is null)
            {
                break;
            }

            var status = WaitForReady(child, readyPath);
            if (status == ChildStatus.Ready)
            {
                TryDelete(readyPath);
                log?.Invoke($"新版本 {staged} 已可交互，交接完成。");
                return new StartupRollbackResult(StartupRollbackOutcome.Launched);
            }

            if (status == ChildStatus.ExitedCleanly)
            {
                // 退出码 0 且没写就绪：多半是「已有实例」自行退出，不是新版本坏了。
                log?.Invoke($"新版本 {staged} 未接管（退出码 0），按正常流程继续。");
                return StartupRollbackResult.None;
            }

            log?.Invoke($"新版本 {staged} 第 {attempt} 次启动失败。");
        }

        Rollback(root, staged, deleteDirectory: true);
        log?.Invoke($"版本 {staged} 连续 {MaxAttempts} 次启动失败，已回滚。");
        return new StartupRollbackResult(StartupRollbackOutcome.RolledBack, staged);
    }
}
