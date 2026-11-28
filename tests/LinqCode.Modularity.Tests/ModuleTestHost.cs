using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Modularity.Loaders;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity.Tests;

internal sealed class TestModule : IModule
{
    public required ModuleDescriptor Descriptor { get; init; }

    public int InitializeCount;

    public int ShutdownCount;

    public Func<IModuleContext, CancellationToken, ValueTask>? OnInitialize { get; set; }

    public Func<CancellationToken, ValueTask>? OnShutdown { get; set; }

    public ValueTask InitializeAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref InitializeCount);
        return OnInitialize?.Invoke(context, cancellationToken) ?? ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref ShutdownCount);
        return OnShutdown?.Invoke(cancellationToken) ?? ValueTask.CompletedTask;
    }
}

internal static class TestModules
{
    public static (TestModule Module, ModuleRegistration Registration) Create(
        string id,
        IReadOnlyList<ModuleDependency>? dependencies = null,
        IReadOnlyList<ModuleContribution>? contributions = null,
        IReadOnlyList<ActivationEvent>? activation = null,
        ModuleKind kind = ModuleKind.Builtin,
        ModuleUnloadPolicy unloadPolicy = ModuleUnloadPolicy.Never)
    {
        var descriptor = new ModuleDescriptor(
            id,
            id,
            "1.0.0",
            "1.0",
            kind,
            unloadPolicy,
            activation ?? [ActivationEvent.Startup],
            contributions ?? Array.Empty<ModuleContribution>(),
            dependencies ?? Array.Empty<ModuleDependency>());
        var module = new TestModule { Descriptor = descriptor };
        return (module, new ModuleRegistration(descriptor, _ => module));
    }
}

internal sealed class ModuleHarness : IDisposable
{
    private readonly bool _ownsRoot;

    public ModuleHarness(params ModuleRegistration[] registrations)
        : this(registrations, CreateRoot(), ownsRoot: true)
    {
    }

    public ModuleHarness(IErrorReporter reporter, params ModuleRegistration[] registrations)
        : this(registrations, CreateRoot(), ownsRoot: true, reporter)
    {
    }

    public ModuleHarness(TimeSpan idleTimeout, params ModuleRegistration[] registrations)
        : this(registrations, CreateRoot(), ownsRoot: true, idleTimeout: idleTimeout)
    {
    }

    public ModuleHarness(ModuleRuntime runtime, params ModuleRegistration[] registrations)
        : this(registrations, CreateRoot(), ownsRoot: true, runtime: runtime)
    {
    }

    public ModuleHarness(
        IReadOnlyList<ModuleRegistration> registrations,
        string root,
        bool ownsRoot = true,
        IErrorReporter? reporter = null,
        TimeSpan? idleTimeout = null,
        ModuleRuntime? runtime = null)
    {
        _ownsRoot = ownsRoot;
        Root = root;
        Directory.CreateDirectory(root);
        Options = new ModuleOptions
        {
            StateRoot = root,
            StateFileName = "modules-state.json",
            ShutdownTimeout = TimeSpan.FromSeconds(2),
            IdleTimeout = idleTimeout ?? TimeSpan.FromMinutes(5),
            FailureThreshold = 3,
            Runtime = runtime ?? ModuleRuntime.V2,
        };
        StateStore = new ModuleStateStore(root, Options.StateFileName);
        Health = new ModuleHealth(Options.FailureWindow, Options.FailureThreshold);
        Contributions = new ContributionRegistry();
        Scheduler = new ActivationScheduler();
        Leases = new LeaseManager();
        Registry = new ModuleRegistry(registrations.Select(item => item.Descriptor));
        Graph = new ModuleGraph(Registry.All);
        Loader = new BuiltinModuleLoader(registrations, new EmptyServiceProvider());
        PluginLoader = new TestKindModuleLoader(ModuleKind.Plugin, registrations);
        ProcessLoader = new TestKindModuleLoader(ModuleKind.Process, registrations);
        Manager = new ModuleManager(
            Registry,
            Graph,
            [Loader, PluginLoader, ProcessLoader],
            new EmptyServiceProvider(),
            Options,
            StateStore,
            Health,
            Contributions,
            Scheduler,
            Leases,
            NullLoggerFactory.Instance,
            reporter);
    }

    public string Root { get; }

    public ModuleOptions Options { get; }

    public ModuleStateStore StateStore { get; }

    public ModuleHealth Health { get; }

    public ContributionRegistry Contributions { get; }

    public ActivationScheduler Scheduler { get; }

    public LeaseManager Leases { get; }

    public ModuleRegistry Registry { get; }

    public ModuleGraph Graph { get; }

    public BuiltinModuleLoader Loader { get; }

    public TestKindModuleLoader PluginLoader { get; }

    public TestKindModuleLoader ProcessLoader { get; }

    public ModuleManager Manager { get; }

    public static string CreateRoot() =>
        Path.Combine(Path.GetTempPath(), "lp-modularity-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Manager.Dispose();
        if (_ownsRoot && Directory.Exists(Root))
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}

internal sealed class TestKindModuleLoader : IModuleLoader
{
    private readonly IReadOnlyDictionary<string, ModuleRegistration> _registrations;

    public TestKindModuleLoader(ModuleKind kind, IEnumerable<ModuleRegistration> registrations)
    {
        Kind = kind;
        _registrations = registrations.ToDictionary(
            registration => registration.Descriptor.Id,
            StringComparer.Ordinal);
    }

    public ModuleKind Kind { get; }

    public ValueTask<IModule> LoadAsync(
        ModuleDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_registrations.TryGetValue(descriptor.Id, out var registration))
        {
            throw new ModuleException(
                ModuleErrorCodes.LoaderMissing,
                $"测试模块未注册：{descriptor.Id}");
        }

        return ValueTask.FromResult(registration.Create(new EmptyServiceProvider()));
    }

    public void Detach(string moduleId)
    {
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
