using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.PluginHost.Loading;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.PluginHost.Tests;

/// <summary>
/// 进程插件端到端：清单放行、命名管道握手、命令代理、超时取消、崩溃隔离。
/// 用真实的 LinqCode.TestProcessPlugin 可执行文件，不 mock 管道。
/// </summary>
public sealed class ProcessPluginTests
{
    [Fact]
    public async Task ManifestCommandsAreProxiedToChildProcess()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.process", PluginSandbox.ProcessPluginCommands);
        var host = sandbox.CreateHost(requirePermissionConfirm: false);

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(5, host.Commands.Count);
        Assert.All(host.Commands, command => Assert.True(command.IsAvailable));

        string? replaced = null;
        await host.ExecuteCommandAsync(
            "uppercase",
            new PluginCommandInvocation(null, "select 1", (text, _) =>
            {
                replaced = text;
                return Task.CompletedTask;
            }),
            CancellationToken.None);

        Assert.Equal("SELECT 1", replaced);
    }

    [Fact]
    public async Task LazyProcessPluginStaysRegisteredUntilFirstClick()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.process", PluginSandbox.ProcessPluginCommands, activation: ["onDemand"]);
        var host = sandbox.CreateHost(requirePermissionConfirm: false);

        await host.LoadAllAsync(CancellationToken.None);

        var handle = host.FindHandle("test.process");
        Assert.NotNull(handle);
        Assert.Equal(PluginState.Registered, handle!.State);
        Assert.Null(handle.ProcessSession);
        Assert.Equal(5, host.Commands.Count);

        string? replaced = null;
        await host.ExecuteCommandAsync(
            "echo",
            new PluginCommandInvocation(null, "1 + 1", (text, _) =>
            {
                replaced = text;
                return Task.CompletedTask;
            }),
            CancellationToken.None);

        Assert.Equal("1 + 1", replaced);
        Assert.Equal(PluginState.Active, handle.State);
        Assert.True(handle.ProcessSession?.IsAlive);
    }

    [Fact]
    public async Task UndeclaredCommandSetIsRejectedAsPlg019()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin(
            "proc",
            "test.process",
            [("commands", "echo", null)]);
        var host = sandbox.CreateHost(requirePermissionConfirm: false);

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.False(result.Success);
        Assert.Equal(PluginErrorCodes.DescriptorMismatch, result.ErrorCode);
        Assert.All(host.Commands, command => Assert.False(command.IsAvailable));
    }

    [Fact]
    public async Task DeniedProcessPermissionIsPlg009AndLaunchesNothing()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.process", PluginSandbox.ProcessPluginCommands);
        var host = sandbox.CreateHost(new StubPermissionPrompt(PluginPermissionDecision.Denied));

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.False(result.Success);
        Assert.Equal(PluginErrorCodes.Permission, result.ErrorCode);
        Assert.Null(host.FindHandle("test.process")!.ProcessSession);
    }

    [Fact]
    public async Task FailingCommandSurfacesPluginMessage()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.process", PluginSandbox.ProcessPluginCommands);
        var host = sandbox.CreateHost(requirePermissionConfirm: false);
        await host.LoadAllAsync(CancellationToken.None);

        var error = await Assert.ThrowsAsync<PluginLoadException>(() =>
            host.ExecuteCommandAsync(
                "fail",
                new PluginCommandInvocation(null, null, (_, _) => Task.CompletedTask),
                CancellationToken.None));

        Assert.Equal(PluginErrorCodes.InitializeFailed, error.Code);
        Assert.Contains("script rejected", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandTimeoutIsPlg022AndProcessStaysUsable()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.process", PluginSandbox.ProcessPluginCommands);
        var host = sandbox.CreateHost(
            requirePermissionConfirm: false,
            processCommandTimeout: TimeSpan.FromMilliseconds(250));
        await host.LoadAllAsync(CancellationToken.None);

        var error = await Assert.ThrowsAsync<PluginLoadException>(() =>
            host.ExecuteCommandAsync(
                "block",
                new PluginCommandInvocation(null, null, (_, _) => Task.CompletedTask),
                CancellationToken.None));

        Assert.Equal(PluginErrorCodes.ProcessTimeout, error.Code);
        Assert.True(host.FindHandle("test.process")!.ProcessSession?.IsAlive);
    }

    [Fact]
    public async Task CrashIsIsolatedAndReportedWithBothSources()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.process", PluginSandbox.ProcessPluginCommands);
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var host = sandbox.CreateHost(requirePermissionConfirm: false, reporter: reporter);
        await host.LoadAllAsync(CancellationToken.None);

        var error = await Assert.ThrowsAsync<PluginLoadException>(() =>
            host.ExecuteCommandAsync(
                "crash",
                new PluginCommandInvocation(null, null, (_, _) => Task.CompletedTask),
                CancellationToken.None));

        Assert.Equal(PluginErrorCodes.ProcessCrashed, error.Code);

        var handle = host.FindHandle("test.process")!;
        Assert.False(handle.ProcessSession?.IsAlive ?? false);

        // 会话报 Source=Process（带退出码），宿主命令层再报 Source=Plugin（带插件 ID）。
        Assert.Contains(sink.Reports, report =>
            report.Source == ErrorSource.Process &&
            report.PluginId == "test.process" &&
            report.Attributes?.ContainsKey("exitCode") == true);
        Assert.Contains(sink.Reports, report =>
            report.Source == ErrorSource.Plugin &&
            report.PluginId == "test.process" &&
            report.Operation == "crash");
    }

    [Fact]
    public async Task UnloadStopsChildProcessAndClearsContributions()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.process", PluginSandbox.ProcessPluginCommands);
        var host = sandbox.CreateHost(requirePermissionConfirm: false);
        await host.LoadAllAsync(CancellationToken.None);

        await host.ExecuteCommandAsync(
            "echo",
            new PluginCommandInvocation(null, "x", (_, _) => Task.CompletedTask),
            CancellationToken.None);

        var session = host.FindHandle("test.process")!.ProcessSession;
        Assert.NotNull(session);
        Assert.True(session!.IsAlive);

        await host.UnloadAsync("test.process", CancellationToken.None);

        Assert.False(session.IsAlive);
        Assert.Empty(host.Commands);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.ExecuteCommandAsync(
                "echo",
                new PluginCommandInvocation(null, null, (_, _) => Task.CompletedTask),
                CancellationToken.None));
    }
}
