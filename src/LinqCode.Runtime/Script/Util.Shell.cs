using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

public static partial class Util
{
    // 宿主交互：跑命令取输出、用默认浏览器打开链接。
    /// <summary>
    /// 执行一条 shell 命令，输出（标准输出 + 标准错误）写到结果区，返回标准输出的每一行。
    /// </summary>
    /// <example>
    /// <code>
    /// Util.Cmd ("git log --oneline -5");
    /// </code>
    /// </example>
    /// <remarks>
    /// 与参考实现同口径：命令输出直接可见，返回值只含标准输出
    /// （所以「只有错误输出的命令」返回空集合是正常的）。
    /// <para>
    /// 默认<b>不设</b>命令超时——参考实现也没有，取消查询会结束整个宿主进程，等价于强杀。
    /// 但「卡住的命令」会把宿主线程一起挂死且无解，所以留一个显式开关：
    /// 传 <paramref name="timeout"/> 时到点连进程树一起结束并抛 <see cref="TimeoutException"/>。
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> Cmd(
        string command,
        string? workingDirectory = null,
        TimeSpan? timeout = null,
        [CallerLineNumber] int sourceLine = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        var isWindows = OperatingSystem.IsWindows();
        var startInfo = new ProcessStartInfo(isWindows ? "cmd.exe" : "/bin/sh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };
        startInfo.ArgumentList.Add(isWindows ? "/c" : "-c");
        startInfo.ArgumentList.Add(command);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动命令进程。");

        // 两个流必须同时读：只读一个时另一路写满管道缓冲区，进程会卡在写、WaitForExit 永远不返回。
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        WaitOrKill(process, command, timeout);
        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();

        var merged = (stderr.Length > 0 ? stdout + Environment.NewLine + stderr : stdout)
            .TrimEnd('\r', '\n');
        if (merged.Length > 0)
        {
            ResultsWriter.Current?.WriteText(merged, "Cmd", sourceLine > 0 ? sourceLine : null);
        }

        return stdout.Length == 0
            ? []
            : stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r'))
                .ToArray();
    }

    /// <summary>用系统默认浏览器打开一个 http/https 链接。</summary>
    /// <remarks>
    /// 只放行 http/https：<c>UseShellExecute</c> 会交给系统协议处理器，
    /// 放任 <c>file:</c>/<c>ms-*:</c> 之类的 scheme 等于让脚本随手拉起本机程序。
    /// </remarks>
    public static void OpenUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("只允许打开 http/https 链接。", nameof(url));
        }

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    /// <summary>等进程结束；给了时限就按时限等，超时连进程树一起结束。</summary>
    /// <remarks>
    /// 结束后还要再等一小段：<c>Kill</c> 只是发信号，子进程的管道句柄要等它真正退出才释放，
    /// 不等就直接读 <c>stdoutTask</c> 会抛 <c>ObjectDisposedException</c>。
    /// 结束失败（已退出 / 无权 / 平台不支持）不影响结论——结论是「超时了」，不是「杀成功了」。
    /// </remarks>
    private static void WaitOrKill(Process process, string command, TimeSpan? timeout)
    {
        if (timeout is not { } limit)
        {
            process.WaitForExit();
            return;
        }

        var milliseconds = limit <= TimeSpan.Zero
            ? 0
            : (int)Math.Min(limit.TotalMilliseconds, int.MaxValue);
        if (process.WaitForExit(milliseconds))
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or NotSupportedException or AggregateException)
        {
            // 已经自己退出了，或者无权结束：都按「命令超时」处理。
        }

        process.WaitForExit(2000);
        throw new TimeoutException(
            $"命令在 {limit.TotalSeconds:0.###} 秒内没有结束，已结束其进程树：{command}");
    }
}
