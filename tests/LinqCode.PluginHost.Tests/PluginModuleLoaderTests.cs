using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Modularity;
using LinqCode.PluginHost.Discovery;
using LinqCode.PluginHost.Modules;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LinqCode.PluginHost.Tests;

/// <summary>
/// 插件进入模块内核：清单映射为 <see cref="ModuleDescriptor"/>，
/// 激活/挂起由 <see cref="IPluginActivationSurface"/> 代理给插件宿主。
/// </summary>
public sealed class PluginModuleLoaderTests
{
    [Fact]
    public void DescriptorMirrorsManifestFields()
    {
        using var sandbox = new PluginSandbox();
        var directory = sandbox.AddPlugin(
            "mapped",
            "TestPlugins.GoodPlugin",
            "test.mapped",
            name: "Mapped Plugin",
            version: "1.2.3",
            manifestVersion: 2,
            unload: "idle",
            activation: ["onCommand:test.mapped.run"],
            contributions: [("commands", "test.mapped.run", "Plugin.Mapped.Run")]);

        var catalog = PluginModuleCatalog.Build(sandbox.CreateOptions());

        var descriptor = Assert.Single(catalog.Descriptors);
        Assert.Equal("test.mapped", descriptor.Id);
        Assert.Equal("Mapped Plugin", descriptor.Name);
        Assert.Equal("1.2.3", descriptor.Version);
        Assert.Equal("1.0", descriptor.ApiVersion);
        Assert.Equal(ModuleKind.Plugin, descriptor.Kind);
        Assert.Equal(ModuleUnloadPolicy.Idle, descriptor.UnloadPolicy);

        var activation = Assert.Single(descriptor.Activation);
        Assert.Equal(ActivationKind.Command, activation.Kind);
        Assert.Equal("test.mapped.run", activation.Target);

        var contribution = Assert.Single(descriptor.Contributions);
        Assert.Equal(ContributionPoints.Command, contribution.Point);
        Assert.Equal("test.mapped.run", contribution.Id);

        Assert.Equal(Path.GetFullPath(directory), descriptor.SourcePath);
        Assert.Empty(catalog.Skipped);
    }

    [Fact]
    public void V1ManifestBecomesStartupModule()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("legacy", "TestPlugins.GoodPlugin", "test.legacy");

        var descriptor = Assert.Single(PluginModuleCatalog.Build(sandbox.CreateOptions()).Descriptors);

        Assert.Equal(ModuleUnloadPolicy.Manual, descriptor.UnloadPolicy);
        Assert.Equal(ActivationKind.Startup, Assert.Single(descriptor.Activation).Kind);
    }

    [Fact]
    public void ProcessPluginAlsoEntersModuleTable()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin("proc", "test.proc", PluginSandbox.ProcessPluginCommands);

        var descriptor = Assert.Single(PluginModuleCatalog.Build(sandbox.CreateOptions()).Descriptors);

        Assert.Equal(ModuleKind.Plugin, descriptor.Kind);
        Assert.Equal("test.proc", descriptor.Id);
        Assert.Contains("process", descriptor.Tags!);
        Assert.Equal(PluginSandbox.ProcessPluginCommands.Length, descriptor.Contributions.Count);
    }

    [Fact]
    public void InvalidManifestIsSkippedInsteadOfFailingTheCatalog()
    {
        using var sandbox = new PluginSandbox();
        sandbox.WriteRawManifest("{ \"id\": ");
        sandbox.AddPlugin("good", "TestPlugins.GoodPlugin", "test.good");

        var catalog = PluginModuleCatalog.Build(sandbox.CreateOptions());

        Assert.Equal("test.good", Assert.Single(catalog.Descriptors).Id);
        Assert.Single(catalog.Skipped);
    }

    [Fact]
    public void IdCollidingWithBuiltinModuleIsSkipped()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("clash", "TestPlugins.GoodPlugin", "lp.ai");

        var catalog = PluginModuleCatalog.Build(sandbox.CreateOptions(), ["lp.ai", "lp.efcore"]);

        Assert.Empty(catalog.Descriptors);
        Assert.Contains(catalog.Skipped, skip => skip.Id == "lp.ai" && skip.Reason.Contains("内置模块"));
    }

    [Fact]
    public void SelfDependencyIsSkipped()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "selfish",
            "TestPlugins.GoodPlugin",
            "test.selfish",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")],
            dependencies: [("test.selfish", ">=1.0")]);

        var catalog = PluginModuleCatalog.Build(sandbox.CreateOptions());

        Assert.Empty(catalog.Descriptors);
        Assert.Contains(catalog.Skipped, skip => skip.Reason.Contains("依赖自身"));
    }

    [Fact]
    public void UserDisabledPluginIsNotRegisteredAsModule()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("off", "TestPlugins.GoodPlugin", "test.off");
        File.WriteAllText(
            Path.Combine(sandbox.StateRoot, PluginHost.PluginStateFileName),
            """{ "version": 2, "disabled": ["test.off"] }""");

        var catalog = PluginModuleCatalog.Build(sandbox.CreateOptions());

        Assert.Empty(catalog.Descriptors);
        Assert.Contains(catalog.Skipped, skip => skip.Reason.Contains("禁用"));
    }

    [Fact]
    public void DisabledHostProducesEmptyCatalog()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("off", "TestPlugins.GoodPlugin", "test.off");

        Assert.Empty(PluginModuleCatalog.Build(sandbox.CreateOptions(enabled: false)).Descriptors);
    }

    [Fact]
    public async Task CompositionRegistersLoaderAndPluginModules()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "wired",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onStartup"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var options = sandbox.CreateOptions(requirePermissionConfirm: false);

        // 与 LinqCode.App 相同的接线顺序：宿主注册 → 插件加载器+描述符 → 内核。
        var services = new ServiceCollection();
        services.AddSingleton(new PluginHost(options));
        var catalog = services.AddPluginModuleLoading(options, ["lp.ai"]);
        services.AddLpModules(
            Array.Empty<ModuleRegistration>(),
            new ModuleOptions { StateRoot = sandbox.StateRoot },
            catalog.Descriptors);

        await using var provider = services.BuildServiceProvider();
        var manager = provider.GetRequiredService<IModuleManager>();

        Assert.Contains(
            manager.Modules,
            module => module.Id == "test.good" && module.Kind == ModuleKind.Plugin);

        await manager.ActivateStartupAsync(CancellationToken.None);
        Assert.Equal(ModuleState.Active, manager.GetState("test.good"));
    }

    [Fact]
    public async Task KernelActivatesPluginAndSuspendKeepsItReloadable()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "good",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onStartup"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var options = sandbox.CreateOptions(requirePermissionConfirm: false);
        var host = new PluginHost(options);
        var descriptors = PluginModuleCatalog.Build(options).Descriptors;

        await using var kernel = CreateKernel(descriptors, host, sandbox.StateRoot);

        await kernel.Manager.ActivateStartupAsync(CancellationToken.None);
        Assert.Equal(ModuleState.Active, kernel.Manager.GetState("test.good"));
        Assert.Equal(PluginState.Active, Assert.Single(host.Plugins).State);

        // 内核卸载不是插件的“本次运行内不可再用”，只是回到可再激活点。
        await kernel.Manager.DeactivateAsync("test.good", CancellationToken.None);
        Assert.Equal(ModuleState.Unloaded, kernel.Manager.GetState("test.good"));
        Assert.Equal(PluginState.Registered, Assert.Single(host.Plugins).State);

        await kernel.Manager.ActivateAsync("test.good", ActivationEvent.OnDemand, CancellationToken.None);
        Assert.Equal(ModuleState.Active, kernel.Manager.GetState("test.good"));
        Assert.Equal(PluginState.Active, Assert.Single(host.Plugins).State);
    }

    [Fact]
    public async Task LazyPluginStaysRegisteredAtStartup()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy",
            "TestPlugins.GoodPlugin",
            "test.lazy",
            manifestVersion: 2,
            activation: ["onCommand:test.lazy.run"],
            contributions: [("commands", "test.lazy.run", "Plugin.Lazy.Run")]);
        var options = sandbox.CreateOptions(requirePermissionConfirm: false);
        var host = new PluginHost(options);
        var descriptors = PluginModuleCatalog.Build(options).Descriptors;

        await using var kernel = CreateKernel(descriptors, host, sandbox.StateRoot);

        // App 的真实顺序：先发现（清单贡献进表），再激活 onStartup 模块。
        await host.LoadAllAsync(CancellationToken.None);
        await kernel.Manager.ActivateStartupAsync(CancellationToken.None);

        Assert.Equal(ActivationKind.Command, Assert.Single(descriptors).Activation[0].Kind);
        Assert.Equal(ModuleState.Registered, kernel.Manager.GetState("test.lazy"));
        Assert.Equal(PluginState.Registered, Assert.Single(host.Plugins).State);
    }

    [Fact]
    public async Task PermissionDenialFaultsModuleAndKeepsPluginCode()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "perm",
            "TestPlugins.PermissionPlugin",
            "test.permission",
            permissions: ["network"],
            manifestVersion: 2,
            activation: ["onStartup"],
            contributions: [("commands", "test.permission.noop", "Plugin.Test.Noop")]);
        var options = sandbox.CreateOptions(
            prompt: new StubPermissionPrompt(PluginPermissionDecision.Denied),
            requirePermissionConfirm: true);
        var host = new PluginHost(options);
        var descriptors = PluginModuleCatalog.Build(options).Descriptors;

        await using var kernel = CreateKernel(descriptors, host, sandbox.StateRoot);

        var error = await Assert.ThrowsAsync<ModuleException>(() =>
            kernel.Manager.ActivateAsync("test.permission", ActivationEvent.Startup, CancellationToken.None)
                .AsTask());

        Assert.Equal(ModuleErrorCodes.ActivationFailed, error.Code);
        Assert.Equal(PluginErrorCodes.Permission, error.Data["PluginErrorCode"]);
        Assert.Equal(ModuleState.Faulted, kernel.Manager.GetState("test.permission"));
    }

    [Fact]
    public async Task FaultedPluginIsReportedToDiagnosticsOnce()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("throwing", "TestPlugins.ThrowingPlugin", "test.throwing");
        var sink = new RecordingErrorSink();
        var reporter = new ErrorReporter(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ErrorReporter>.Instance,
            [sink]);
        var options = sandbox.CreateOptions(requirePermissionConfirm: false, reporter: reporter);
        var host = new PluginHost(options);
        var descriptors = PluginModuleCatalog.Build(options).Descriptors;

        await using var kernel = CreateKernel(descriptors, host, sandbox.StateRoot, reporter);
        await Assert.ThrowsAsync<ModuleException>(() =>
            kernel.Manager.ActivateAsync("test.throwing", ActivationEvent.Startup, CancellationToken.None).AsTask());

        // 插件侧一条 Source=Plugin（加载失败），内核侧一条 Source=Module（模块激活失败）。
        Assert.Contains(sink.Reports, report => report.Source == ErrorSource.Plugin && report.PluginId == "test.throwing");
        Assert.Contains(sink.Reports, report => report.Source == ErrorSource.Module && report.ModuleId == "test.throwing");
    }

    [Fact]
    public void LoaderRejectsNonPluginDescriptor()
    {
        using var sandbox = new PluginSandbox();
        var loader = new PluginModuleLoader(sandbox.CreateHost());
        var descriptor = new ModuleDescriptor(
            "test.builtin",
            "test.builtin",
            "1.0.0",
            "1.0",
            ModuleKind.Builtin,
            ModuleUnloadPolicy.Never,
            [ActivationEvent.Startup],
            Array.Empty<ModuleContribution>(),
            Array.Empty<ModuleDependency>());

        var error = Assert.Throws<ModuleException>(() =>
            loader.LoadAsync(descriptor, CancellationToken.None).AsTask().GetAwaiter().GetResult());

        Assert.Equal(ModuleErrorCodes.ContractMismatch, error.Code);
    }

    [Fact]
    public async Task ConcurrentStartupAndModuleActivationLoadsPluginOnce()
    {
        using var sandbox = new PluginSandbox();
        var directory = sandbox.AddPlugin(
            "counting",
            "TestPlugins.CountingPlugin",
            "test.counting",
            manifestVersion: 2,
            activation: ["onStartup"],
            contributions: [("commands", "test.counting.run", "Plugin.Test.Counting")]);
        var options = sandbox.CreateOptions(requirePermissionConfirm: false);
        var host = new PluginHost(options);

        var loadAll = host.LoadAllAsync(CancellationToken.None);
        var activate = host.ActivateForModuleAsync("test.counting", directory, CancellationToken.None);
        await Task.WhenAll(loadAll, activate);

        var log = Path.Combine(sandbox.DataRoot, "test.counting", "init.log");
        Assert.True(File.Exists(log));
        Assert.Equal("init\n", File.ReadAllText(log));
        Assert.Equal(PluginState.Active, Assert.Single(host.Plugins).State);
    }

    [Fact]
    public void DiscoveryCacheIsSharedAndInvalidatesOnManifestChange()
    {
        using var sandbox = new PluginSandbox();
        var directory = sandbox.AddPlugin(
            "cached",
            "TestPlugins.GoodPlugin",
            "test.cached",
            name: "Before",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.cached.run", "Plugin.Test.Run")]);
        var cache = new PluginDiscoveryCache();
        var options = sandbox.CreateOptions(discoveryCache: cache);

        Assert.Equal("Before", Assert.Single(PluginModuleCatalog.Build(options).Descriptors).Name);
        Assert.Equal(1, cache.Count);
        Assert.Equal("Before", Assert.Single(PluginModuleCatalog.Build(options).Descriptors).Name);

        sandbox.AddPlugin(
            "cached",
            "TestPlugins.GoodPlugin",
            "test.cached",
            name: "After",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.cached.run", "Plugin.Test.Run")]);
        File.SetLastWriteTimeUtc(
            Path.Combine(directory, "plugin.json"),
            DateTime.UtcNow.AddMinutes(1));

        Assert.Equal("After", Assert.Single(PluginModuleCatalog.Build(options).Descriptors).Name);
    }

    private static KernelHandle CreateKernel(
        IReadOnlyList<ModuleDescriptor> descriptors,
        PluginHost host,
        string stateRoot,
        IErrorReporter? reporter = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IPluginActivationSurface>(host);
        services.AddSingleton<IModuleLoader>(_ => new PluginModuleLoader(host));
        services.AddLpModules(
            Array.Empty<ModuleRegistration>(),
            new ModuleOptions
            {
                StateRoot = stateRoot,
                ShutdownTimeout = TimeSpan.FromSeconds(5),
            },
            descriptors);
        if (reporter is not null)
        {
            services.AddSingleton(reporter);
        }

        return new KernelHandle(services.BuildServiceProvider());
    }

    private sealed class KernelHandle : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public KernelHandle(ServiceProvider provider)
        {
            _provider = provider;
            Manager = provider.GetRequiredService<IModuleManager>();
        }

        public IModuleManager Manager { get; }

        public ValueTask DisposeAsync() => _provider.DisposeAsync();
    }
}
