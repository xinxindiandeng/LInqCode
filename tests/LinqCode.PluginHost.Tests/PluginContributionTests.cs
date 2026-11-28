using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using Xunit;

namespace LinqCode.PluginHost.Tests;

/// <summary>
/// 贡献表从「有实现没人用」变成唯一命令来源：插件发现阶段就把清单贡献写进去，
/// UI 只读这张表，宿主自己的 <c>Commands</c> 也由它投影。
/// </summary>
public sealed class PluginContributionTests
{
    [Fact]
    public async Task LazyPluginCommandLandsInSharedRegistryBeforeActivation()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var registry = new ContributionRegistry();
        var host = sandbox.CreateHost(contributions: registry);

        var report = await host.LoadAllAsync(CancellationToken.None);

        Assert.Equal(PluginState.Registered, Assert.Single(report.Results).State);
        var registered = Assert.Single(registry.ForPoint(ContributionPoints.Command));
        Assert.Equal("test.good.insert", registered.Contribution.Id);
        Assert.Equal("test.good", registered.ModuleId);
        var descriptor = Assert.IsType<PluginCommandDescriptor>(registered.Value);
        Assert.True(descriptor.IsAvailable);
        Assert.Equal("Plugin.Test.Insert", descriptor.TextKey);
    }

    [Fact]
    public async Task CommandsPropertyIsDerivedFromRegistryNotFromHandles()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var registry = new ContributionRegistry();
        var host = sandbox.CreateHost(contributions: registry);
        await host.LoadAllAsync(CancellationToken.None);

        Assert.Single(host.Commands);

        // 直接把插件的贡献从表里摘掉：若 Commands 还在读宿主内部句柄，这里不会变。
        registry.Detach("test.good");

        Assert.Empty(host.Commands);
    }

    [Fact]
    public async Task DisabledPluginKeepsCommandButMarksItUnavailable()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var registry = new ContributionRegistry();
        var host = sandbox.CreateHost(contributions: registry);
        await host.LoadAllAsync(CancellationToken.None);

        await host.DisableAsync("test.good", CancellationToken.None);

        var descriptor = Assert.IsType<PluginCommandDescriptor>(
            Assert.Single(registry.ForPoint(ContributionPoints.Command)).Value);
        Assert.False(descriptor.IsAvailable);
        Assert.False(Assert.Single(host.Commands).IsAvailable);
    }

    [Fact]
    public async Task UnloadedPluginDisappearsFromRegistry()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "lazy",
            "TestPlugins.GoodPlugin",
            "test.good",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.good.insert", "Plugin.Test.Insert")]);
        var registry = new ContributionRegistry();
        var host = sandbox.CreateHost(contributions: registry);
        await host.LoadAllAsync(CancellationToken.None);

        await host.UnloadAsync("test.good", CancellationToken.None);

        Assert.Empty(registry.ForPoint(ContributionPoints.Command));
        Assert.Empty(host.Commands);
    }

    [Fact]
    public async Task ManifestContributionNameFillsDescriptorDisplayName()
    {
        using var sandbox = new PluginSandbox();
        var directory = sandbox.AddPlugin(
            "named",
            "TestPlugins.GoodPlugin",
            "test.named",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.named.run", "Plugin.Missing.Key")]);
        var manifestPath = Path.Combine(directory, "plugin.json");
        var json = File.ReadAllText(manifestPath).Replace(
            "\"textKey\": \"Plugin.Missing.Key\"",
            "\"textKey\": \"Plugin.Missing.Key\",\n      \"name\": \"Run Named\"",
            StringComparison.Ordinal);
        File.WriteAllText(manifestPath, json);

        var registry = new ContributionRegistry();
        var host = sandbox.CreateHost(contributions: registry);
        await host.LoadAllAsync(CancellationToken.None);

        var descriptor = Assert.IsType<PluginCommandDescriptor>(
            Assert.Single(registry.ForPoint(ContributionPoints.Command)).Value);
        Assert.Equal("Run Named", descriptor.DisplayName);
    }

    [Fact]
    public async Task HostWithoutInjectedRegistryStillPopulatesItsOwn()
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

        await host.LoadAllAsync(CancellationToken.None);

        // 没接外部贡献表时宿主自建一个，保证这条路径在任何宿主里都被执行到。
        Assert.Single(host.Commands);
    }
}
