using LinqCode.Abstractions.Modules;
using Xunit;

namespace LinqCode.Modularity.Tests;

public sealed class ModuleGraphTests
{
    [Fact]
    public void TopologicalOrderPutsDependenciesFirst()
    {
        var dependency = TestModules.Create("test.graph.dep").Module.Descriptor;
        var dependent = TestModules.Create(
            "test.graph.main",
            [new ModuleDependency("test.graph.dep")]).Module.Descriptor;

        var plan = new ModuleGraph([dependent, dependency]).Build();

        Assert.Empty(plan.Errors);
        Assert.Equal(["test.graph.dep", "test.graph.main"], plan.Ordered);
    }

    [Fact]
    public void MissingRequiredDependencyIsReported()
    {
        var descriptor = TestModules.Create(
            "test.graph.missing",
            [new ModuleDependency("test.graph.absent")]).Module.Descriptor;

        var plan = new ModuleGraph([descriptor]).Build();

        var error = Assert.Single(plan.Errors);
        Assert.Equal(ModuleErrorCodes.MissingDependency, error.Code);
        Assert.DoesNotContain("test.graph.missing", plan.Ordered);
    }

    [Fact]
    public void CycleIsReported()
    {
        var first = TestModules.Create(
            "test.graph.cycle.a",
            [new ModuleDependency("test.graph.cycle.b")]).Module.Descriptor;
        var second = TestModules.Create(
            "test.graph.cycle.b",
            [new ModuleDependency("test.graph.cycle.a")]).Module.Descriptor;

        var plan = new ModuleGraph([first, second]).Build();

        Assert.NotEmpty(plan.Errors);
        Assert.Contains(plan.Errors, error => error.Code == ModuleErrorCodes.DependencyCycle);
    }

    [Fact]
    public void DependentsAreIndexed()
    {
        var dependency = TestModules.Create("test.graph.base").Module.Descriptor;
        var dependent = TestModules.Create(
            "test.graph.child",
            [new ModuleDependency("test.graph.base")]).Module.Descriptor;

        var graph = new ModuleGraph([dependency, dependent]);

        Assert.Equal(["test.graph.child"], graph.GetDependents("test.graph.base"));
    }
}

public sealed class ModuleContractTests
{
    [Theory]
    [InlineData("onStartup", ActivationKind.Startup, null)]
    [InlineData("onDemand", ActivationKind.OnDemand, null)]
    [InlineData("onCommand:test.cmd", ActivationKind.Command, "test.cmd")]
    [InlineData("onConnection:lp.efcore.sqlite", ActivationKind.Connection, "lp.efcore.sqlite")]
    public void ActivationEventRoundTrips(string key, ActivationKind kind, string? target)
    {
        Assert.True(ActivationEvent.TryParse(key, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal(kind, parsed.Kind);
        Assert.Equal(target, parsed.Target);
        Assert.Equal(key, parsed.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("startup")]
    [InlineData("onCommand:")]
    [InlineData("onUnknown:test")]
    public void InvalidActivationEventIsRejected(string key)
    {
        Assert.False(ActivationEvent.TryParse(key, out _));
    }
}

public sealed class ModuleHealthTests
{
    [Fact]
    public void FailureWindowExpiresOldErrors()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var health = new ModuleHealth(TimeSpan.FromSeconds(10), 2, () => now);

        Assert.False(health.RecordFailure("test.health", "MOD006"));
        now = now.AddSeconds(11);
        Assert.False(health.RecordFailure("test.health", "MOD006"));
        Assert.True(health.RecordFailure("test.health", "MOD006"));
        Assert.Equal(2, health.Count("test.health"));

        health.RecordSuccess("test.health");
        Assert.Equal(0, health.Count("test.health"));
    }
}
