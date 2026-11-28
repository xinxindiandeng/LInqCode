using LinqCode.Abstractions.Modules;
using Xunit;

namespace LinqCode.Modularity.Tests;

public sealed class ContributionRegistryTests
{
    [Fact]
    public void ReplaceSwapsWholeModuleContributionSet()
    {
        var registry = new ContributionRegistry();
        registry.Register("mod.a", new ModuleContribution(ContributionPoints.Command, "a.one"), "1");
        registry.Register("mod.a", new ModuleContribution(ContributionPoints.Command, "a.two"), "2");

        registry.Replace(
            "mod.a",
            [
                new RegisteredContribution(
                    "mod.a",
                    new ModuleContribution(ContributionPoints.Command, "a.three"),
                    "3"),
            ]);

        var commands = registry.ForPoint(ContributionPoints.Command);
        Assert.Equal("a.three", Assert.Single(commands).Contribution.Id);
    }

    [Fact]
    public void ReplaceKeepsOtherModulesUntouched()
    {
        var registry = new ContributionRegistry();
        registry.Register("mod.b", new ModuleContribution(ContributionPoints.Driver, "b.driver"), null);

        registry.Replace(
            "mod.a",
            [new RegisteredContribution("mod.a", new ModuleContribution(ContributionPoints.Command, "a.one"), null)]);

        Assert.Single(registry.ForPoint(ContributionPoints.Driver));
        Assert.Single(registry.ForPoint(ContributionPoints.Command));
    }

    [Fact]
    public void ReplaceWithDuplicateIdInsideBatchThrowsAndLeavesRegistryIntact()
    {
        var registry = new ContributionRegistry();
        registry.Register("mod.a", new ModuleContribution(ContributionPoints.Command, "a.old"), "old");

        var exception = Assert.Throws<ModuleException>(() => registry.Replace(
            "mod.a",
            [
                new RegisteredContribution("mod.a", new ModuleContribution(ContributionPoints.Command, "a.same"), null),
                new RegisteredContribution("mod.a", new ModuleContribution(ContributionPoints.Command, "a.same"), null),
            ]));

        Assert.Equal(ModuleErrorCodes.InvalidDescriptor, exception.Code);

        // 批内校验先于落盘：失败后旧贡献必须还在，否则菜单会先空掉。
        Assert.Equal("a.old", Assert.Single(registry.ForPoint(ContributionPoints.Command)).Contribution.Id);
    }

    [Fact]
    public void ReplaceRejectsIdOwnedByAnotherModuleAndKeepsState()
    {
        var registry = new ContributionRegistry();
        registry.Register("mod.b", new ModuleContribution(ContributionPoints.Command, "shared.id"), null);
        registry.Register("mod.a", new ModuleContribution(ContributionPoints.Command, "a.own"), null);

        var exception = Assert.Throws<ModuleException>(() => registry.Replace(
            "mod.a",
            [new RegisteredContribution("mod.a", new ModuleContribution(ContributionPoints.Command, "shared.id"), null)]));

        Assert.Equal(ModuleErrorCodes.InvalidDescriptor, exception.Code);
        Assert.Equal(2, registry.ForPoint(ContributionPoints.Command).Count);
    }

    [Fact]
    public void ReplaceWithEmptySetDetachesModule()
    {
        var registry = new ContributionRegistry();
        registry.Register("mod.a", new ModuleContribution(ContributionPoints.Command, "a.one"), null);

        registry.Replace("mod.a", []);

        Assert.Empty(registry.Snapshot());
    }

    [Fact]
    public void RegisterRejectsDuplicateIdWithinPoint()
    {
        var registry = new ContributionRegistry();
        registry.Register("mod.a", new ModuleContribution(ContributionPoints.Command, "dup"), null);

        var exception = Assert.Throws<ModuleException>(
            () => registry.Register("mod.b", new ModuleContribution(ContributionPoints.Command, "dup"), null));

        Assert.Equal(ModuleErrorCodes.InvalidDescriptor, exception.Code);
    }
}
