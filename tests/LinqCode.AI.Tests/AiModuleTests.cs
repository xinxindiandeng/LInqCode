using LinqCode.Abstractions.Modules;
using LinqCode.AI;
using LinqCode.Modularity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class AiModuleTests
{
    [Fact]
    public void DescriptorIsLazyAndNeverUnloads()
    {
        Assert.Equal(ModuleUnloadPolicy.Never, AiModule.Descriptor.UnloadPolicy);
        Assert.DoesNotContain(
            AiModule.Descriptor.Activation,
            activation => activation.Kind == ActivationKind.Startup);
        Assert.Contains(
            AiModule.Descriptor.Activation,
            activation => activation.Kind == ActivationKind.Command &&
                activation.Target == AiModule.OpenCommand);
    }

    [Fact]
    public async Task ModuleStaysRegisteredUntilAiCommand()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-ai-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddLpModules(
                [AiModule.CreateRegistration(new AiModuleOptions())],
                new ModuleOptions { StateRoot = root });
            await using var provider = services.BuildServiceProvider();
            var manager = provider.GetRequiredService<IModuleManager>();

            await manager.ActivateStartupAsync(CancellationToken.None);

            Assert.Equal(ModuleState.Registered, manager.GetState(AiModule.ModuleId));
            Assert.Empty(manager.Contributions);

            await manager.ActivateEventAsync(
                new ActivationEvent(ActivationKind.Command, AiModule.OpenCommand),
                CancellationToken.None);

            Assert.Equal(ModuleState.Active, manager.GetState(AiModule.ModuleId));
            Assert.Equal(2, manager.Contributions.Count);
            Assert.Contains(
                manager.Contributions,
                contribution => contribution.Contribution.Id == AiModule.OpenCommand);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}