using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.PluginHost.Tests;

public sealed class PluginHostTests
{
    [Fact]
    public async Task GoodPluginLoadsAndRunsCommand()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("good", "TestPlugins.GoodPlugin", "test.good");
        var host = sandbox.CreateHost();

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.True(result.Success);
        var plugin = Assert.Single(host.Plugins);
        Assert.Equal("test.good", plugin.Id);
        Assert.Equal(PluginState.Active, plugin.State);

        var command = Assert.Single(host.Commands);
        Assert.Equal("test.good.insert", command.Id);
        Assert.Equal("Plugin.Test.Insert", command.TextKey);

        string? replaced = null;
        await host.ExecuteCommandAsync(command.Id, Invocation(text => replaced = text), CancellationToken.None);
        Assert.Equal("// inserted by plugin", replaced);
    }

    [Fact]
    public async Task ThrowingPluginIsFaultedButOthersLoad()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("good", "TestPlugins.GoodPlugin", "test.good");
        sandbox.AddPlugin("throwing", "TestPlugins.ThrowingPlugin", "test.throwing");
        var host = sandbox.CreateHost();

        await host.LoadAllAsync(CancellationToken.None);

        var good = Assert.Single(host.Plugins, plugin => plugin.Id == "test.good");
        var throwing = Assert.Single(host.Plugins, plugin => plugin.Id == "test.throwing");
        Assert.Equal(PluginState.Active, good.State);
        Assert.Equal(PluginState.Faulted, throwing.State);
        Assert.Equal(PluginErrorCodes.InitializeFailed, throwing.ErrorCode);
    }

    [Fact]
    public async Task SlowPluginTimesOutAsPlg010()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("slow", "TestPlugins.SlowPlugin", "test.slow");
        var host = sandbox.CreateHost(initializeTimeout: TimeSpan.FromMilliseconds(200));

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.False(result.Success);
        Assert.Equal(PluginErrorCodes.InitializeTimeout, result.ErrorCode);
        Assert.Equal(PluginState.Faulted, Assert.Single(host.Plugins).State);
    }

    [Fact]
    public async Task UndeclaredCapabilityRegistrationIsPlg008()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "unauthorized",
            "TestPlugins.UnauthorizedPlugin",
            "test.unauthorized",
            capabilities: ["resultRenderer"]);
        var host = sandbox.CreateHost();

        var report = await host.LoadAllAsync(CancellationToken.None);

        Assert.Equal(PluginErrorCodes.Capability, Assert.Single(report.Results).ErrorCode);
        Assert.Empty(host.Commands);
    }

    [Fact]
    public async Task MetadataMismatchIsPlg008()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("mismatch", "TestPlugins.MismatchedPlugin", "test.mismatch");
        var host = sandbox.CreateHost();

        var report = await host.LoadAllAsync(CancellationToken.None);

        Assert.Equal(PluginErrorCodes.Capability, Assert.Single(report.Results).ErrorCode);
    }

    [Fact]
    public async Task MissingEntryTypeIsPlg007()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("badtype", "TestPlugins.DoesNotExist", "test.badtype");
        var host = sandbox.CreateHost();

        var report = await host.LoadAllAsync(CancellationToken.None);

        Assert.Equal(PluginErrorCodes.EntryType, Assert.Single(report.Results).ErrorCode);
    }

    [Fact]
    public async Task MissingDependencyIsPlg012()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "dependent",
            "TestPlugins.GoodPlugin",
            "test.dependent",
            dependencies: [("test.missing", "^1.0.0")]);
        var host = sandbox.CreateHost();

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.False(result.Success);
        Assert.Equal(PluginErrorCodes.Dependency, result.ErrorCode);
        Assert.Equal(PluginState.Faulted, Assert.Single(host.Plugins).State);
    }

    [Fact]
    public async Task DependencyOrderLoadsBaseFirst()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("a-dependent", "TestPlugins.PermissionPlugin", "test.permission",
            dependencies: [("test.good", "^1.0.0")]);
        sandbox.AddPlugin("z-base", "TestPlugins.GoodPlugin", "test.good");
        var host = sandbox.CreateHost();

        var report = await host.LoadAllAsync(CancellationToken.None);

        Assert.All(report.Results, result => Assert.True(result.Success));
        Assert.Equal(2, host.Plugins.Count);
        Assert.Equal(2, host.Plugins.Count(plugin => plugin.State == PluginState.Active));
    }

    [Fact]
    public async Task DeniedPermissionKeepsPluginInactiveAsPlg009()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "perm",
            "TestPlugins.PermissionPlugin",
            "test.permission",
            permissions: ["network"]);
        var prompt = new StubPermissionPrompt(PluginPermissionDecision.Denied);
        var host = sandbox.CreateHost(prompt);

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.Equal(PluginErrorCodes.Permission, result.ErrorCode);
        var plugin = Assert.Single(host.Plugins);
        Assert.Equal(PluginState.Faulted, plugin.State);
        Assert.False(plugin.IsActive);
        Assert.Equal(1, prompt.Calls);
        Assert.Equal<PluginPermissions?>(PluginPermissions.Network, prompt.LastRequested);
    }

    [Fact]
    public async Task GrantedPermissionIsReusedWithoutRepromptAndUpgradeReprompts()
    {
        using var sandbox = new PluginSandbox();
        const string entryType = "TestPlugins.PermissionPlugin";
        const string id = "test.permission";
        sandbox.AddPlugin("perm", entryType, id, permissions: ["network"]);

        var firstPrompt = new StubPermissionPrompt(PluginPermissionDecision.Allowed);
        var first = sandbox.CreateHost(firstPrompt);
        await first.LoadAllAsync(CancellationToken.None);

        Assert.Equal(1, firstPrompt.Calls);
        Assert.Equal(PluginState.Active, Assert.Single(first.Plugins).State);

        var secondPrompt = new StubPermissionPrompt(PluginPermissionDecision.Denied);
        var second = sandbox.CreateHost(secondPrompt);
        await second.LoadAllAsync(CancellationToken.None);

        Assert.Equal(0, secondPrompt.Calls);
        Assert.Equal(PluginState.Active, Assert.Single(second.Plugins).State);

        sandbox.AddPlugin("perm", entryType, id, permissions: ["network", "clipboard"]);
        var upgradePrompt = new StubPermissionPrompt(PluginPermissionDecision.AllowedForSession);
        var third = sandbox.CreateHost(upgradePrompt);
        await third.LoadAllAsync(CancellationToken.None);

        Assert.Equal(1, upgradePrompt.Calls);
        Assert.Equal<PluginPermissions?>(
            PluginPermissions.Network | PluginPermissions.Clipboard,
            upgradePrompt.LastRequested);
        Assert.Equal(PluginState.Active, Assert.Single(third.Plugins).State);
    }

    [Fact]
    public async Task ThreeCommandFailuresDisablePluginAsPlg016()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("fail", "TestPlugins.FailingCommandPlugin", "test.failing-command");
        var host = sandbox.CreateHost();
        await host.LoadAllAsync(CancellationToken.None);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                host.ExecuteCommandAsync("test.failing.run", Invocation(), CancellationToken.None));
        }

        var plugin = Assert.Single(host.Plugins);
        Assert.Equal(PluginState.Disabled, plugin.State);
        Assert.Equal(PluginErrorCodes.DisabledByFailures, plugin.ErrorCode);
        Assert.Empty(host.Commands);
    }

    [Fact]
    public async Task UnloadReleasesPluginAndRegistrations()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("good", "TestPlugins.GoodPlugin", "test.good");
        var host = sandbox.CreateHost();
        await host.LoadAllAsync(CancellationToken.None);
        var handle = host.FindHandle("test.good");
        Assert.NotNull(handle);

        await host.UnloadAsync("test.good", CancellationToken.None);

        var plugin = Assert.Single(host.Plugins);
        Assert.Equal(PluginState.Unloaded, plugin.State);
        Assert.Null(plugin.ErrorCode);
        Assert.Empty(host.Commands);
        Assert.False(handle!.Probe!.IsAlive);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.EnableAsync("test.good", CancellationToken.None));
    }

    [Fact]
    public async Task DisablePersistsAndEnableReloads()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("good", "TestPlugins.GoodPlugin", "test.good");
        var host = sandbox.CreateHost();
        await host.LoadAllAsync(CancellationToken.None);

        await host.DisableAsync("test.good", CancellationToken.None);
        Assert.Equal(PluginState.Disabled, Assert.Single(host.Plugins).State);
        Assert.Empty(host.Commands);

        var restarted = sandbox.CreateHost();
        await restarted.LoadAllAsync(CancellationToken.None);
        Assert.Equal(PluginState.Disabled, Assert.Single(restarted.Plugins).State);

        await restarted.EnableAsync("test.good", CancellationToken.None);
        Assert.Equal(PluginState.Active, Assert.Single(restarted.Plugins).State);
        Assert.Single(restarted.Commands);
    }

    [Fact]
    public async Task DriverPluginExposesFactory()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "driver",
            "TestPlugins.DriverPlugin",
            "test.driver",
            capabilities: ["dataContextDriver"]);
        var host = sandbox.CreateHost();

        await host.LoadAllAsync(CancellationToken.None);

        var registration = Assert.Single(host.Drivers);
        Assert.Equal("test.driver", registration.Id);
        Assert.Equal("test.driver", registration.PluginId);
        var factory = Assert.Single(host.DriverFactories);
        Assert.Equal("test.driver", factory.Id);
        Assert.Equal("Test Driver", factory.Create().Name);
    }

    [Fact]
    public async Task RendererAndLanguagePluginRegistersAndUnloads()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "renderer-language",
            "TestPlugins.RendererLanguagePlugin",
            "test.renderer-language",
            capabilities: ["resultRenderer", "language"]);
        var host = sandbox.CreateHost();

        await host.LoadAllAsync(CancellationToken.None);

        Assert.Equal(PluginState.Active, Assert.Single(host.Plugins).State);

        await host.UnloadAsync("test.renderer-language", CancellationToken.None);

        Assert.Equal(PluginState.Unloaded, Assert.Single(host.Plugins).State);
    }

    [Fact]
    public async Task DisabledPluginsOptionLoadsNothing()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("good", "TestPlugins.GoodPlugin", "test.good");
        var host = new PluginHost(new PluginHostOptions
        {
            PluginRoots = [sandbox.PluginsRoot],
            DataRoot = sandbox.DataRoot,
            StateRoot = sandbox.StateRoot,
            Enabled = false,
        });

        var report = await host.LoadAllAsync(CancellationToken.None);

        Assert.Empty(report.Results);
        Assert.Empty(host.Plugins);
    }

    [Fact]
    public async Task ConcurrentLoadsShareSingleAttemptAndStayActive()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("good", "TestPlugins.GoodPlugin", "test.good");
        var host = sandbox.CreateHost();

        var first = host.LoadAllAsync(CancellationToken.None);
        var second = host.LoadAllAsync(CancellationToken.None);
        var reports = await Task.WhenAll(first, second);

        Assert.All(reports, report => Assert.True(Assert.Single(report.Results).Success));
        Assert.Equal(PluginState.Active, Assert.Single(host.Plugins).State);

        // 已成功加载后再次调用直接返回快照，不会重复注册命令。
        var third = await host.LoadAllAsync(CancellationToken.None);
        Assert.True(Assert.Single(third.Results).Success);
        Assert.Single(host.Commands);
    }

    [Fact]
    public async Task LazyCommandIsVisibleBeforeLoadAndActivatesOnClick()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var host = sandbox.CreateHost();

        var report = await host.LoadAllAsync(CancellationToken.None);

        var result = Assert.Single(report.Results);
        Assert.False(result.Success);
        Assert.Equal(PluginState.Registered, result.State);
        var handle = host.FindHandle("test.good");
        Assert.NotNull(handle);
        Assert.Null(handle!.Plugin);

        var command = Assert.Single(host.Commands);
        Assert.Equal("test.good.insert", command.Id);
        Assert.True(command.IsAvailable);

        string? replaced = null;
        await host.ExecuteCommandAsync(command.Id, Invocation(text => replaced = text), CancellationToken.None);

        Assert.Equal("// inserted by plugin", replaced);
        Assert.Equal(PluginState.Active, Assert.Single(host.Plugins).State);
        Assert.NotNull(handle.Plugin);
    }

    [Fact]
    public async Task ConcurrentLazyClicksActivatePluginOnce()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "counting",
            "TestPlugins.CountingPlugin",
            "test.counting",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.counting.run", "Plugin.Test.Counting")]);
        var host = sandbox.CreateHost();
        await host.LoadAllAsync(CancellationToken.None);

        var clicks = Enumerable.Range(0, 10)
            .Select(_ => host.ExecuteCommandAsync("test.counting.run", Invocation(), CancellationToken.None));
        await Task.WhenAll(clicks);

        Assert.Equal(PluginState.Active, Assert.Single(host.Plugins).State);
        var initLog = Path.Combine(sandbox.DataRoot, "test.counting", "init.log");
        Assert.Single(File.ReadAllLines(initLog));
    }

    [Fact]
    public async Task DisabledLazyPluginStaysVisibleButCannotExecute()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy-disabled",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var host = sandbox.CreateHost();
        await host.LoadAllAsync(CancellationToken.None);

        await host.DisableAsync("test.good", CancellationToken.None);

        Assert.Equal(PluginState.Disabled, Assert.Single(host.Plugins).State);
        var command = Assert.Single(host.Commands);
        Assert.False(command.IsAvailable);
        Assert.Null(host.FindHandle("test.good")!.Plugin);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.ExecuteCommandAsync(command.Id, Invocation(), CancellationToken.None));
    }

    [Fact]
    public async Task PermissionDeniedOnFirstClickLeavesPluginFaulted()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy-permission",
            "TestPlugins.PermissionPlugin",
            "test.permission",
            permissions: ["network"],
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.permission.noop", "Plugin.Test.Noop")]);
        var prompt = new StubPermissionPrompt(PluginPermissionDecision.Denied);
        var host = sandbox.CreateHost(prompt);
        await host.LoadAllAsync(CancellationToken.None);

        Assert.Equal(0, prompt.Calls);
        var command = Assert.Single(host.Commands);
        Assert.True(command.IsAvailable);

        var exception = await Assert.ThrowsAsync<PluginLoadException>(() =>
            host.ExecuteCommandAsync(command.Id, Invocation(), CancellationToken.None));

        Assert.Equal(PluginErrorCodes.Permission, exception.Code);
        Assert.Equal(1, prompt.Calls);
        Assert.Equal(PluginState.Faulted, Assert.Single(host.Plugins).State);
        Assert.False(Assert.Single(host.Commands).IsAvailable);
        Assert.Null(host.FindHandle("test.permission")!.Plugin);
    }

    [Fact]
    public async Task DeclaredCommandWithoutRegistrationIsPlg019()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "mismatch-contribution",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onStartup"],
            contributions: [("commands", "test.good.other", "Plugin.Test.Other")]);
        var host = sandbox.CreateHost();

        var result = Assert.Single((await host.LoadAllAsync(CancellationToken.None)).Results);

        Assert.False(result.Success);
        Assert.Equal(PluginErrorCodes.DescriptorMismatch, result.ErrorCode);
        Assert.Equal(PluginState.Faulted, Assert.Single(host.Plugins).State);
    }

    [Fact]
    public async Task InitializationFailureCarriesQueryableReportId()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("throwing-report", "TestPlugins.ThrowingPlugin", "test.throwing");
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var host = sandbox.CreateHost(reporter: reporter);

        var result = Assert.Single((await host.LoadAllAsync(CancellationToken.None)).Results);

        Assert.False(result.Success);
        Assert.NotNull(result.ReportId);
        var report = reporter.Find(result.ReportId!);
        Assert.NotNull(report);
        Assert.Equal(ErrorSource.Plugin, report.Source);
        Assert.Equal("test.throwing", report.PluginId);
        Assert.Equal("Load", report.Operation);
        Assert.Single(sink.Reports);
    }

    [Fact]
    public async Task CommandFailuresCarryPluginIdAndCircuitBreak()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("fail-report", "TestPlugins.FailingCommandPlugin", "test.failing-command");
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var host = sandbox.CreateHost(reporter: reporter);
        await host.LoadAllAsync(CancellationToken.None);

        string? reportId = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                host.ExecuteCommandAsync("test.failing.run", Invocation(), CancellationToken.None));
            reportId = exception.Data["ReportId"] as string;
            Assert.False(string.IsNullOrEmpty(reportId));
        }

        var plugin = Assert.Single(host.Plugins);
        Assert.Equal(PluginState.Disabled, plugin.State);
        Assert.Equal(PluginErrorCodes.DisabledByFailures, plugin.ErrorCode);

        var report = Assert.Single(sink.Reports);
        Assert.Equal(reportId, report.ReportId);
        Assert.Equal(ErrorSource.Plugin, report.Source);
        Assert.Equal("test.failing-command", report.PluginId);
        Assert.Equal("test.failing.run", report.Operation);

        var group = Assert.Single(reporter.Groups());
        Assert.Equal(3, group.Count);
        Assert.Equal(2, group.SuppressedCount);
    }

    [Fact]
    public async Task ReportedCommandFailureDoesNotPinPluginAfterUnload()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("fail-unload", "TestPlugins.FailingCommandPlugin", "test.failing-command");
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var host = sandbox.CreateHost(reporter: reporter);
        await host.LoadAllAsync(CancellationToken.None);
        var handle = host.FindHandle("test.failing-command");
        Assert.NotNull(handle);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.ExecuteCommandAsync("test.failing.run", Invocation(), CancellationToken.None));
        Assert.Single(sink.Reports);

        await host.UnloadAsync("test.failing-command", CancellationToken.None);

        Assert.Equal(PluginState.Unloaded, handle!.State);
        Assert.False(handle.Probe!.IsAlive);
    }

    private static PluginCommandInvocation Invocation(Action<string>? onReplace = null) =>
        new(null, null, (text, _) =>
        {
            onReplace?.Invoke(text);
            return Task.CompletedTask;
        });
}
