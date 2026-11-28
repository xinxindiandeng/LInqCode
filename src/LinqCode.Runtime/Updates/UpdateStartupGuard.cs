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
public static class UpdateStartupGuard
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

    /// <summary>
    /// 把当前指针退回上一版本（上一版本目录不可用时清空指针），并写下回滚提示。
    /// </summary>
    /// <param name="installRoot">更新根目录。</param>
    /// <param name="failedVersion">启动失败的版本。</param>
    /// <param name="deleteDirectory">是否把失败版本目录移入 <c>trash/</c>。</param>
    public static void Rollback(string installRoot, string failedVersion, bool deleteDirectory = true)
    {
        var root = Path.GetFullPath(installRoot);
        var previous = UpdateInstaller.ReadPointer(root, UpdateInstaller.PreviousPointer);
        var previousDirectory = string.IsNullOrWhiteSpace(previous) ? null : Path.Combine(root, "versions", previous);
        var canFallBack = previousDirectory is not null
            && !string.Equals(previous, failedVersion, StringComparison.OrdinalIgnoreCase)
            && FindExecutable(previousDirectory) is not null;

        if (canFallBack)
        {
            AtomicFile.WriteAllText(Path.Combine(root, UpdateInstaller.CurrentPointer), previous!);
            // 只回滚一级：清掉 previous，避免两个坏版本把指针来回弹。
            TryDelete(Path.Combine(root, UpdateInstaller.PreviousPointer));
        }
        else
        {
            TryDelete(Path.Combine(root, UpdateInstaller.CurrentPointer));
        }

        if (deleteDirectory)
        {
            MoveToTrash(Path.Combine(root, "versions", failedVersion), root, failedVersion);
        }

        AtomicFile.WriteAllText(Path.Combine(root, NoticeFileName), failedVersion);
    }

    /// <summary>读取并清除回滚提示；没有提示返回 null。</summary>
    public static string? ConsumeRollbackNotice(string installRoot)
    {
        var path = Path.Combine(Path.GetFullPath(installRoot), NoticeFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var text = File.ReadAllText(path).Trim();
        TryDelete(path);
        return text.Length == 0 ? null : text;
    }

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
            File.WriteAllText(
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

    private static string? FindExecutable(string versionDirectory)
    {
        if (!Directory.Exists(versionDirectory))
        {
            return null;
        }

        var candidates = new List<string>();
        if (Path.GetFileName(Environment.ProcessPath) is { Length: > 0 } current)
        {
            candidates.Add(current);
        }

        candidates.Add("LinqCode.exe");
        candidates.Add("LinqCode.Arc.exe");

        foreach (var name in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(versionDirectory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static Process? StartChild(string executable, string installRoot, Action<string>? log)
    {
        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable)!,
            };
            startInfo.Environment[ChildVariable] = "1";
            startInfo.Environment[InstallRootVariable] = installRoot;
            return Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            log?.Invoke($"拉起 {executable} 失败：{ex.Message}");
            return null;
        }
    }

    private static ChildStatus WaitForReady(Process child, string readyPath)
    {
        var deadline = DateTime.UtcNow + ReadyTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(readyPath))
            {
                return ChildStatus.Ready;
            }

            if (child.HasExited)
            {
                return child.ExitCode == 0 ? ChildStatus.ExitedCleanly : ChildStatus.Crashed;
            }

            Thread.Sleep(100);
        }

        try
        {
            child.Kill(entireProcessTree: true);
            child.WaitForExit(2000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // 已经退出或无权结束：按失败处理即可。
        }

        return ChildStatus.TimedOut;
    }

    private static string ResolveRunningVersion()
    {
        var informational = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(informational) ? "0.0.0" : informational;
    }

    private static void MoveToTrash(string versionDirectory, string root, string version)
    {
        if (!Directory.Exists(versionDirectory))
        {
            return;
        }

        try
        {
            var trash = Path.Combine(root, "trash", $"{version}-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
            Directory.CreateDirectory(Path.GetDirectoryName(trash)!);
            Directory.Move(versionDirectory, trash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录仍被执行中的子进程占用时不强删：指针已回退，残留目录不影响正确性。
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不影响判定。
        }
    }

    private enum ChildStatus
    {
        Ready,
        ExitedCleanly,
        Crashed,
        TimedOut,
    }
}
