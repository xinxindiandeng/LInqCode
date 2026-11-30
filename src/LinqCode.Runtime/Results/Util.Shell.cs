using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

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
    /// ponytail: 不设命令超时。取消查询会结束整个宿主进程，等价于强杀；
    /// 若以后要支持「不杀宿主也能取消长命令」，这里得加 CancellationToken 与 Kill(entireProcessTree)。
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> Cmd(
        string command,
        string? workingDirectory = null,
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
        process.WaitForExit();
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
}
