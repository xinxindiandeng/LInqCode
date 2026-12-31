using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.PluginHost.Loading;
using LinqCode.Protocol.Plugins;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.PluginHost.Tests;

public sealed class ProcessPluginSessionTests
{
    [Fact]
    public async Task HandshakeAndEchoCommandRoundTrip()
    {
        var executable = FindProcessPlugin();
        await using var session = CreateSession(executable);

        var hello = await session.StartAsync(executable, "test.process", CancellationToken.None);

        Assert.Equal("test.process", hello.PluginId);
        Assert.True(session.IsAlive);
        var response = await session.ExecuteCommandAsync(
            new PluginCommandRequest("echo", @"C:\query.linq", "1 + 1"),
            CancellationToken.None);
        Assert.True(response.Success);
        Assert.Equal("1 + 1", response.ScriptText);
    }

    [Fact]
    public async Task CommandTimeoutCancelsWithoutKillingPlugin()
    {
        var executable = FindProcessPlugin();
        await using var session = CreateSession(
            executable,
            new ProcessPluginOptions
            {
                AllowedExecutables = [executable],
                // 250ms 在共享 runner 上会偶发把随后的 echo 也判超时（管道 + JSON-RPC 往返抖动），
                // 这里留 8 倍余量：block 是无限等待，2s 一样会触发超时。
                CommandTimeout = TimeSpan.FromSeconds(2),
                CancelGrace = TimeSpan.FromSeconds(2),
            });
        await session.StartAsync(executable, "test.process", CancellationToken.None);

        var error = await Assert.ThrowsAsync<PluginLoadException>(() =>
            session.ExecuteCommandAsync(
                new PluginCommandRequest("block", null, null),
                CancellationToken.None));

        Assert.Equal(PluginErrorCodes.ProcessTimeout, error.Code);
        Assert.True(session.IsAlive);

        var response = await session.ExecuteCommandAsync(
            new PluginCommandRequest("echo", null, "still alive"),
            CancellationToken.None);
        Assert.True(response.Success);
        Assert.Equal("still alive", response.ScriptText);
    }

    [Fact]
    public async Task CrashedCommandIsIsolatedAndReported()
    {
        var executable = FindProcessPlugin();
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        await using var session = CreateSession(
            executable,
            new ProcessPluginOptions
            {
                AllowedExecutables = [executable],
                CommandTimeout = TimeSpan.FromSeconds(5),
            },
            reporter);
        await session.StartAsync(executable, "test.process", CancellationToken.None);

        var error = await Assert.ThrowsAsync<PluginLoadException>(() =>
            session.ExecuteCommandAsync(
                new PluginCommandRequest("crash", null, null),
                CancellationToken.None));

        Assert.Equal(PluginErrorCodes.ProcessCrashed, error.Code);
        Assert.False(session.IsAlive);
        Assert.Equal(7, session.ExitCode);

        var report = Assert.Single(sink.Reports);
        Assert.Equal(ErrorSource.Process, report.Source);
        Assert.Equal("test.process", report.PluginId);
        Assert.Equal("crash", report.Operation);
        Assert.NotNull(report.Attributes);
        Assert.Equal("7", report.Attributes!["exitCode"]);
    }

    [Fact]
    public async Task EmptyWhitelistRejectsProcessLaunch()
    {
        var executable = FindProcessPlugin();
        await using var session = new ProcessPluginSession(new ProcessPluginOptions());

        var error = await Assert.ThrowsAsync<PluginLoadException>(() =>
            session.StartAsync(executable, "test.process", CancellationToken.None));

        Assert.Equal(PluginErrorCodes.ProcessStart, error.Code);
    }

    private static ProcessPluginSession CreateSession(
        string executable,
        ProcessPluginOptions? options = null,
        IErrorReporter? reporter = null) =>
        new(
            options ?? new ProcessPluginOptions { AllowedExecutables = [executable] },
            reporter);

    /// <summary>
    /// 辅助进程的可执行文件名。Unix 上 apphost 没有 <c>.exe</c> 后缀，
    /// 写死会让 Linux / macOS 上这条测试直接失败（找不到文件 → Assert 红）。
    /// </summary>
    private static string ProcessPluginFileName =>
        OperatingSystem.IsWindows() ? "LinqCode.TestProcessPlugin.exe" : "LinqCode.TestProcessPlugin";

    private static string FindProcessPlugin()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var configuration = current.Name;
        while (current is not null &&
               !string.Equals(current.Name, "artifacts", StringComparison.OrdinalIgnoreCase))
        {
            current = current.Parent;
        }

        Assert.NotNull(current);
        var bin = Path.Combine(current!.FullName, "bin");
        var direct = Path.Combine(bin, "LinqCode.TestProcessPlugin", configuration, ProcessPluginFileName);
        if (File.Exists(direct))
        {
            return direct;
        }

        var discovered = Directory
            .GetFiles(bin, ProcessPluginFileName, SearchOption.AllDirectories)
            .FirstOrDefault(path => path.Contains(
                $"{Path.DirectorySeparatorChar}{configuration}{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase))
            ?? Directory
                .GetFiles(bin, ProcessPluginFileName, SearchOption.AllDirectories)
                .FirstOrDefault();
        Assert.NotNull(discovered);
        return discovered!;
    }
}
