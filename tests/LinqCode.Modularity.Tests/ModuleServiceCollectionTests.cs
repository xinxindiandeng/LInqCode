using LinqCode.Abstractions.Modules;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LinqCode.Modularity.Tests;

public sealed class ModuleServiceCollectionTests
{
    [Fact]
    public async Task AddLpModulesBuildsManagerAndRunsConfigureServices()
    {
        var root = ModuleHarness.CreateRoot();
        try
        {
            var (module, registration) = TestModules.Create("test.di");
            var probe = new Probe();
            var configured = false;
            var configuredRegistration = registration with
            {
                ConfigureServices = services =>
                {
                    configured = true;
                    services.AddSingleton(probe);
                },
            };

            var services = new ServiceCollection();
            services.AddLpModules(
                [configuredRegistration],
                new ModuleOptions { StateRoot = root, StateFileName = "modules-state.json" });

            await using var provider = services.BuildServiceProvider();
            Assert.True(configured);

            var manager = provider.GetRequiredService<IModuleManager>();
            Assert.IsType<ModuleManager>(manager);
            await manager.ActivateStartupAsync(CancellationToken.None);

            Assert.Equal(ModuleState.Active, manager.GetState("test.di"));
            Assert.Same(probe, provider.GetRequiredService<Probe>());
            Assert.Single(manager.Modules);
            Assert.Equal(1, module.InitializeCount);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class Probe
    {
    }
}
