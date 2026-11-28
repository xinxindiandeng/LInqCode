using LinqCode.Abstractions.Modules;

namespace LinqCode.Drivers.EFCore;

/// <summary>内置 EF Core 驱动模块：首次激活时向贡献表登记连接类型。</summary>
public sealed class EfCoreModule : IModule
{
    public const string ModuleId = "lp.drivers.efcore";

    public static ModuleDescriptor Descriptor { get; } = new(
        ModuleId,
        "EF Core Drivers",
        "1.0.0",
        "1.0",
        ModuleKind.Builtin,
        ModuleUnloadPolicy.Never,
        [
            ActivationEvent.Startup,
            new ActivationEvent(ActivationKind.Connection, SqliteDriver.Id),
            new ActivationEvent(ActivationKind.Connection, SqlServerDriver.Id),
        ],
        [
            new ModuleContribution("dataContextDrivers", SqliteDriver.Id, "SQLite"),
            new ModuleContribution("dataContextDrivers", SqlServerDriver.Id, "SQL Server"),
        ],
        Array.Empty<ModuleDependency>(),
        ["drivers"]);

    ModuleDescriptor IModule.Descriptor => Descriptor;
    public ValueTask InitializeAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var driver in EfCoreDrivers.CreateAll().OfType<EfCoreDriverBase>())
        {
            context.Contributions.Register(
                ModuleId,
                new ModuleContribution("dataContextDrivers", driver.DriverId, driver.Name),
                driver);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
