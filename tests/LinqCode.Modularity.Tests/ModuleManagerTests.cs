using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.Modularity.Tests;

public sealed class ModuleManagerTests
{
    [Fact]
    public async Task StartupActivatesDependenciesFirst()
    {
        var order = new List<string>();
        var (dependency, dependencyRegistration) = TestModules.Create("test.dep");
        dependency.OnInitialize = (_, _) =>
        {
            order.Add("test.dep");
            return ValueTask.CompletedTask;
        };
        var (module, moduleRegistration) = TestModules.Create(
            "test.main",
            [new ModuleDependency("test.dep")]);
        module.OnInitialize = (_, _) =>
        {
            order.Add("test.main");
            return ValueTask.CompletedTask;
        };

        using var harness = new ModuleHarness(dependencyRegistration, moduleRegistration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        Assert.Equal(["test.dep", "test.main"], order);
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.dep"));
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.main"));
    }

    [Fact]
    public async Task OptionalMissingDependencyDoesNotBlockActivation()
    {
        var (module, registration) = TestModules.Create(
            "test.optional",
            [new ModuleDependency("test.missing", Optional: true)]);

        using var harness = new ModuleHarness(registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.optional"));
        Assert.Equal(1, module.InitializeCount);
    }

    [Fact]
    public async Task DependencyCycleFaultsBothModules()
    {
        var (_, first) = TestModules.Create("test.cycle.a", [new ModuleDependency("test.cycle.b")]);
        var (_, second) = TestModules.Create("test.cycle.b", [new ModuleDependency("test.cycle.a")]);

        using var harness = new ModuleHarness(first, second);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        Assert.Equal(ModuleState.Faulted, harness.Manager.GetState("test.cycle.a"));
        Assert.Equal(ModuleState.Faulted, harness.Manager.GetState("test.cycle.b"));
    }

    [Fact]
    public async Task ExternalLeaseBlocksUnloadUntilReleased()
    {
        var (_, registration) = TestModules.Create(
            "test.leased",
            unloadPolicy: ModuleUnloadPolicy.Manual);
        using var harness = new ModuleHarness(registration);
        await harness.Manager.ActivateAsync(
            "test.leased",
            ActivationEvent.OnDemand,
            CancellationToken.None);

        var lease = await harness.Manager.AcquireAsync(
            "test.leased",
            "test.owner",
            CancellationToken.None);

        var error = await Assert.ThrowsAsync<ModuleException>(() =>
            harness.Manager.DeactivateAsync("test.leased", CancellationToken.None).AsTask());
        Assert.Equal(ModuleErrorCodes.Leased, error.Code);

        await lease.DisposeAsync();
        await harness.Manager.DeactivateAsync("test.leased", CancellationToken.None);
        Assert.Equal(ModuleState.Unloaded, harness.Manager.GetState("test.leased"));
    }

    [Fact]
    public async Task ActiveDependentBlocksDependencyUnload()
    {
        var (_, dependency) = TestModules.Create(
            "test.base",
            unloadPolicy: ModuleUnloadPolicy.Manual);
        var (_, dependent) = TestModules.Create(
            "test.child",
            [new ModuleDependency("test.base")],
            unloadPolicy: ModuleUnloadPolicy.Manual);

        using var harness = new ModuleHarness(dependency, dependent);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        var error = await Assert.ThrowsAsync<ModuleException>(() =>
            harness.Manager.DeactivateAsync("test.base", CancellationToken.None).AsTask());
        Assert.Equal(ModuleErrorCodes.ActiveDependents, error.Code);

        await harness.Manager.DeactivateAsync("test.child", CancellationToken.None);
        await harness.Manager.DeactivateAsync("test.base", CancellationToken.None);
        Assert.Equal(ModuleState.Unloaded, harness.Manager.GetState("test.base"));
    }

    [Fact]
    public async Task DisablePersistsUntilExplicitlyEnabled()
    {
        var (_, registration) = TestModules.Create("test.toggle");
        using var harness = new ModuleHarness(registration);
        await harness.Manager.ActivateAsync(
            "test.toggle",
            ActivationEvent.OnDemand,
            CancellationToken.None);

        await harness.Manager.SetEnabledAsync("test.toggle", false, CancellationToken.None);
        Assert.Equal(ModuleState.Disabled, harness.Manager.GetState("test.toggle"));
        Assert.True(harness.StateStore.IsDisabled("test.toggle"));
        Assert.True(new ModuleStateStore(harness.Root).IsDisabled("test.toggle"));

        await harness.Manager.SetEnabledAsync("test.toggle", true, CancellationToken.None);
        Assert.Equal(ModuleState.Registered, harness.Manager.GetState("test.toggle"));
        Assert.False(harness.StateStore.IsDisabled("test.toggle"));
    }

    [Fact]
    public async Task FailedInitializationFaultsModule()
    {
        var (module, registration) = TestModules.Create("test.broken");
        module.OnInitialize = (_, _) => throw new InvalidOperationException("boom");

        using var harness = new ModuleHarness(registration);
        var error = await Assert.ThrowsAsync<ModuleException>(() =>
            harness.Manager.ActivateAsync(
                "test.broken",
                ActivationEvent.Startup,
                CancellationToken.None).AsTask());

        Assert.Equal(ModuleErrorCodes.ActivationFailed, error.Code);
        Assert.Equal(ModuleState.Faulted, harness.Manager.GetState("test.broken"));
        Assert.Equal(1, module.ShutdownCount);
    }

    [Fact]
    public async Task ActivationFailureCarriesKernelReportId()
    {
        var (module, registration) = TestModules.Create("test.broken-report");
        module.OnInitialize = (_, _) => throw new InvalidOperationException("boom");

        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        using var harness = new ModuleHarness(reporter, registration);

        var error = await Assert.ThrowsAsync<ModuleException>(() =>
            harness.Manager.ActivateAsync(
                "test.broken-report",
                ActivationEvent.Startup,
                CancellationToken.None).AsTask());

        var reportId = error.Data["ReportId"] as string;
        Assert.NotNull(reportId);
        var report = reporter.Find(reportId!);
        Assert.NotNull(report);
        Assert.Equal(ErrorSource.Module, report.Source);
        Assert.Equal("test.broken-report", report.ModuleId);
        Assert.Equal(ModuleState.Faulted, harness.Manager.GetState("test.broken-report"));
        Assert.Single(sink.Reports);
    }

    [Fact]
    public async Task DisabledDiagnosticsModuleDoesNotDisableErrorCapture()
    {
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        using var harness = new ModuleHarness(
            reporter,
            new ModuleRegistration(DiagnosticsModule.Descriptor, _ => new DiagnosticsModule()));

        await harness.Manager.SetEnabledAsync(DiagnosticsContract.ModuleId, false, CancellationToken.None);

        var error = await Assert.ThrowsAsync<ModuleException>(() =>
            harness.Manager.ActivateAsync(
                DiagnosticsContract.ModuleId,
                new ActivationEvent(ActivationKind.Command, DiagnosticsContract.OpenCommand),
                CancellationToken.None).AsTask());

        Assert.Equal(ModuleErrorCodes.Disabled, error.Code);
        Assert.Equal(ModuleState.Disabled, harness.Manager.GetState(DiagnosticsContract.ModuleId));

        var reportId = reporter.Report(
            new InvalidOperationException("still captured"),
            new ErrorContext { Source = ErrorSource.Application, ComponentId = "Test" });

        Assert.NotEqual("--------", reportId);
        Assert.NotNull(reporter.Find(reportId));
        Assert.Single(sink.Reports);
    }

    [Fact]
    public async Task ConcurrentActivationRunsInitializeOnce()
    {
        var (module, registration) = TestModules.Create("test.singleflight");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        module.OnInitialize = async (_, _) =>
        {
            entered.TrySetResult();
            await release.Task;
        };

        using var harness = new ModuleHarness(registration);
        var first = harness.Manager
            .ActivateAsync("test.singleflight", ActivationEvent.OnDemand, CancellationToken.None)
            .AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = harness.Manager
            .ActivateAsync("test.singleflight", ActivationEvent.OnDemand, CancellationToken.None)
            .AsTask();
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, module.InitializeCount);
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.singleflight"));
    }

    [Fact]
    public async Task UnloadDetachesContributions()
    {
        var (module, registration) = TestModules.Create(
            "test.contrib",
            unloadPolicy: ModuleUnloadPolicy.Manual);
        module.OnInitialize = (context, _) =>
        {
            context.Contributions.Register(
                context.Descriptor.Id,
                new ModuleContribution("commands", "test.contrib.command"));
            return ValueTask.CompletedTask;
        };

        using var harness = new ModuleHarness(registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);
        Assert.Single(harness.Manager.Contributions);

        await harness.Manager.DeactivateAsync("test.contrib", CancellationToken.None);
        Assert.Empty(harness.Manager.Contributions);
    }

    [Fact]
    public async Task NeverModuleDeactivateIsNoOp()
    {
        var (module, registration) = TestModules.Create("test.never");
        using var harness = new ModuleHarness(registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        await harness.Manager.DeactivateAsync("test.never", CancellationToken.None);

        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.never"));
        Assert.Equal(0, module.ShutdownCount);
    }

    [Fact]
    public async Task DisableNeverModuleStillUnloadsRuntime()
    {
        var (module, registration) = TestModules.Create("test.never-disable");
        using var harness = new ModuleHarness(registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        await harness.Manager.SetEnabledAsync("test.never-disable", false, CancellationToken.None);

        Assert.Equal(ModuleState.Disabled, harness.Manager.GetState("test.never-disable"));
        Assert.Equal(1, module.ShutdownCount);
    }

    [Fact]
    public async Task IdleModuleUnloadsAfterTimeout()
    {
        var (module, registration) = TestModules.Create(
            "test.idle",
            unloadPolicy: ModuleUnloadPolicy.Idle);
        using var harness = new ModuleHarness(TimeSpan.FromMilliseconds(100), registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.idle"));

        await WaitForStateAsync(harness.Manager, "test.idle", ModuleState.Unloaded);

        Assert.Equal(1, module.ShutdownCount);
    }

    [Fact]
    public async Task IdleTimerRestartsAfterLeaseRelease()
    {
        var (module, registration) = TestModules.Create(
            "test.idle-lease",
            unloadPolicy: ModuleUnloadPolicy.Idle);
        using var harness = new ModuleHarness(TimeSpan.FromMilliseconds(250), registration);
        await harness.Manager.ActivateAsync(
            "test.idle-lease",
            ActivationEvent.OnDemand,
            CancellationToken.None);
        var lease = await harness.Manager.AcquireAsync(
            "test.idle-lease",
            "test.owner",
            CancellationToken.None);

        await Task.Delay(600);
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.idle-lease"));
        Assert.Equal(0, module.ShutdownCount);

        await lease.DisposeAsync();
        await WaitForStateAsync(harness.Manager, "test.idle-lease", ModuleState.Unloaded);
        Assert.Equal(1, module.ShutdownCount);
    }

    [Fact]
    public async Task IdleDependencyStaysActiveWhileDependentHoldsIt()
    {
        var (dependencyModule, dependency) = TestModules.Create(
            "test.idle-base",
            dependencies: null,
            contributions: null,
            activation: [ActivationEvent.OnDemand],
            unloadPolicy: ModuleUnloadPolicy.Idle);
        var (_, dependent) = TestModules.Create(
            "test.idle-child",
            [new ModuleDependency("test.idle-base")],
            unloadPolicy: ModuleUnloadPolicy.Manual);

        using var harness = new ModuleHarness(TimeSpan.FromMilliseconds(100), dependency, dependent);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        await Task.Delay(400);
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.idle-base"));

        await harness.Manager.DeactivateAsync("test.idle-child", CancellationToken.None);
        await WaitForStateAsync(harness.Manager, "test.idle-base", ModuleState.Unloaded);
        Assert.Equal(1, dependencyModule.ShutdownCount);
    }

    [Fact]
    public async Task DisableActiveDependencyReportsActiveDependents()
    {
        var (_, dependency) = TestModules.Create(
            "test.disable-base",
            unloadPolicy: ModuleUnloadPolicy.Manual);
        var (_, dependent) = TestModules.Create(
            "test.disable-child",
            [new ModuleDependency("test.disable-base")],
            unloadPolicy: ModuleUnloadPolicy.Manual);

        using var harness = new ModuleHarness(dependency, dependent);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        var error = await Assert.ThrowsAsync<ModuleException>(() =>
            harness.Manager.SetEnabledAsync("test.disable-base", false, CancellationToken.None).AsTask());
        Assert.Equal(ModuleErrorCodes.ActiveDependents, error.Code);
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.disable-base"));
        Assert.False(harness.StateStore.IsDisabled("test.disable-base"));

        await harness.Manager.SetEnabledAsync("test.disable-child", false, CancellationToken.None);
        await harness.Manager.SetEnabledAsync("test.disable-base", false, CancellationToken.None);
        Assert.Equal(ModuleState.Disabled, harness.Manager.GetState("test.disable-base"));
    }

    [Fact]
    public async Task UnloadProbeReportsLeakedPluginWithoutBlockingUnload()
    {
        var (module, registration) = TestModules.Create(
            "test.probe-leak",
            kind: ModuleKind.Plugin,
            unloadPolicy: ModuleUnloadPolicy.Manual);
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        using var harness = new ModuleHarness(reporter, registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        await harness.Manager.DeactivateAsync("test.probe-leak", CancellationToken.None);

        Assert.Equal(ModuleState.Unloaded, harness.Manager.GetState("test.probe-leak"));
        GC.KeepAlive(module);
        var report = Assert.Single(sink.Reports);
        Assert.Equal(ErrorSource.Module, report.Source);
        Assert.Equal("test.probe-leak", report.ModuleId);
        Assert.Equal("UnloadProbe", report.Operation);

        await harness.Manager.ActivateAsync(
            "test.probe-leak",
            ActivationEvent.OnDemand,
            CancellationToken.None);
        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.probe-leak"));
    }

    [Fact]
    public async Task UnloadProbePassesWhenPluginInstanceIsCollected()
    {
        var descriptor = new ModuleDescriptor(
            "test.probe-ok",
            "test.probe-ok",
            "1.0.0",
            "1.0",
            ModuleKind.Plugin,
            ModuleUnloadPolicy.Manual,
            [ActivationEvent.Startup],
            Array.Empty<ModuleContribution>(),
            Array.Empty<ModuleDependency>());
        WeakReference? probe = null;
        var registration = new ModuleRegistration(descriptor, _ =>
        {
            var created = new TestModule { Descriptor = descriptor };
            probe = new WeakReference(created);
            return created;
        });
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        using var harness = new ModuleHarness(reporter, registration);

        await harness.Manager.ActivateStartupAsync(CancellationToken.None);
        await harness.Manager.DeactivateAsync("test.probe-ok", CancellationToken.None);

        Assert.Equal(ModuleState.Unloaded, harness.Manager.GetState("test.probe-ok"));
        Assert.NotNull(probe);
        Assert.False(probe!.IsAlive);
        Assert.Empty(sink.Reports);
    }

    private static async Task WaitForStateAsync(
        IModuleManager manager,
        string moduleId,
        ModuleState expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (manager.GetState(moduleId) == expected)
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.Equal(expected, manager.GetState(moduleId));
    }
    [Fact]
    public async Task PluginCircuitBreakerIsSessionOnlyAndNotPersisted()
    {
        // 插件“被禁用”的持久化真相只有一份：插件宿主的 plugin-state.json。
        // 内核熔断若也写 modules-state.json，重启后两边会互相打脸。
        var (module, registration) = TestModules.Create(
            "test.fuse",
            kind: ModuleKind.Plugin,
            unloadPolicy: ModuleUnloadPolicy.Manual);
        module.OnInitialize = (_, _) => throw new InvalidOperationException("初始化故意失败");
        using var harness = new ModuleHarness(registration);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Assert.ThrowsAsync<ModuleException>(() =>
                harness.Manager.ActivateAsync("test.fuse", ActivationEvent.OnDemand, CancellationToken.None).AsTask());
        }

        Assert.Equal(ModuleState.Disabled, harness.Manager.GetState("test.fuse"));
        Assert.False(harness.StateStore.IsDisabled("test.fuse"));
    }
}
