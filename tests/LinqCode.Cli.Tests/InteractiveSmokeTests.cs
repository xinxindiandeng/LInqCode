using System.Diagnostics;
using System.Text;
using Xunit;

namespace LinqCode.Cli.Tests;

/// <summary>
/// 真进程冒烟：<c>lprun</c> 跑一段带回调的脚本必须在限时内退出。
/// </summary>
/// <remarks>
/// 【为什么必须是真进程】进程内测试（<c>InteractiveScriptTests</c>）能证明「没有结果区就不保活」，
/// 但「CLI 的收尾路径上还有没有别的挂点」只有真跑一次才知道 ——
/// 审计时 <c>lprun</c> 跑同一段脚本是 30 秒超时被杀、exit=124，而单元测试全绿。
/// <para>
/// 找不到 CLI 产物时是可见的 Skip（不写死 <c>debug</c> 目录名：CI 用 Release 构建）。
/// </para>
/// </remarks>
public sealed class InteractiveSmokeTests
{
    [CliFact]
    public async Task ScriptWithButtonCallbackExitsInsteadOfHanging()
    {
        var cli = CliPaths.Dll!;

        var directory = Path.Combine(Path.GetTempPath(), "lp-cli-smoke", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var script = Path.Combine(directory, "interactive.linq");
        try
        {
            // 不写 using：真实 LINQPad 脚本就是这样，默认 using 必须够用。
            await File.WriteAllTextAsync(
                script,
                """
                var button = new Button("点我", b => { ("点了").Dump(); });
                button.Dump();
                ("完成").Dump();
                """,
                new UTF8Encoding(false));

            var (exitCode, stdout, stderr) = await RunAsync(cli, script).ConfigureAwait(true);

            Assert.True(exitCode == 0, $"lprun 退出码 {exitCode}；stderr：{stderr}");
            Assert.Contains("完成", stdout, StringComparison.Ordinal);
            Assert.Contains("点我", stdout, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string cli, string script)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(cli);
        info.ArgumentList.Add(script);

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        // 上限放宽到 60 秒：并行跑全量测试时子进程编译会明显变慢（实测曾超过 20 秒）；
        // 真正的保活挂死是无限等待，60 秒仍能稳定抓到。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("lprun 60 秒内没有退出：交互脚本挂死了（保活循环在等一个不会来的点击？）。");
        }

        return (process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }
}

/// <summary>需要 <c>lprun.dll</c> 构建产物的用例：产物缺失时标记 Skip（可见），不静默通过。</summary>
internal sealed class CliFactAttribute : FactAttribute
{
    public CliFactAttribute()
    {
        if (CliPaths.Dll is null)
        {
            Skip = "未找到 lprun.dll 构建产物（先构建解决方案）";
        }
    }
}

/// <summary>CLI 产物的定位：从测试输出目录向上找配置目录，再回到 <c>LinqCode.Cli</c> 的输出。</summary>
internal static class CliPaths
{
    public static string? Dll { get; } = Find();

    private static string? Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
             directory is not null;
             directory = directory.Parent)
        {
            if (!string.Equals(directory.Name, "debug", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(directory.Name, "release", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // 输出布局是 artifacts/bin/<工程>/<配置>；同级工程在 artifacts/bin/LinqCode.Cli/<配置>。
            var binRoot = directory.Parent?.Parent;
            if (binRoot is null)
            {
                continue;
            }

            var candidate = Path.GetFullPath(Path.Combine(
                binRoot.FullName,
                "LinqCode.Cli",
                directory.Name,
                "lprun.dll"));
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
