using LinqCode.PluginHost;
using LinqCode.PluginHost.Discovery;
using Xunit;

namespace LinqCode.PluginHost.Tests;

public sealed class DiscoveryTests
{
    private static readonly PluginHostEnvironment Environment = PluginHostEnvironment.Default;

    [Fact]
    public void HigherPriorityRootWinsDuplicateId()
    {
        using var sandbox = new PluginSandbox();
        var secondRoot = Path.Combine(Path.GetDirectoryName(sandbox.PluginsRoot)!, "plugins2");
        Directory.CreateDirectory(secondRoot);
        sandbox.AddPlugin("first", "TestPlugins.GoodPlugin", "test.good");
        sandbox.AddPlugin("second", "TestPlugins.GoodPlugin", "test.good", root: secondRoot);

        var items = PluginDiscovery.Discover([sandbox.PluginsRoot, secondRoot], Environment);

        Assert.Equal(2, items.Count);
        var valid = Assert.Single(items, item => item.IsValid);
        Assert.Equal(sandbox.PluginsRoot, Path.GetDirectoryName(valid.Directory));

        var duplicate = Assert.Single(items, item => !item.IsValid);
        Assert.Equal(PluginErrorCodes.DuplicateId, duplicate.ErrorCode);
        Assert.Equal(secondRoot, Path.GetDirectoryName(duplicate.Directory));
    }

    [Fact]
    public void ApiMismatchIsPlg004()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("api", "TestPlugins.GoodPlugin", "test.good", apiVersion: "9.0");

        var item = Assert.Single(PluginDiscovery.Discover([sandbox.PluginsRoot], Environment));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.ApiVersion, item.ErrorCode);
    }

    [Fact]
    public void HostVersionMismatchIsPlg005()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin("host", "TestPlugins.GoodPlugin", "test.good", requiresHost: ">=2.0");

        var item = Assert.Single(PluginDiscovery.Discover([sandbox.PluginsRoot], Environment));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.HostVersion, item.ErrorCode);
    }

    [Fact]
    public void MissingEntryAssemblyIsPlg006()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "missing-entry",
            "TestPlugins.GoodPlugin",
            "test.good",
            entryAssembly: "Missing.dll");

        var item = Assert.Single(PluginDiscovery.Discover([sandbox.PluginsRoot], Environment));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.EntryMissing, item.ErrorCode);
    }

    [Fact]
    public void EntryPathEscapeIsPlg017()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "escape",
            "TestPlugins.GoodPlugin",
            "test.good",
            entryAssembly: "../evil.dll");

        var item = Assert.Single(PluginDiscovery.Discover([sandbox.PluginsRoot], Environment));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.PathEscape, item.ErrorCode);
    }

    [Fact]
    public void InvalidManifestKeepsReasonAndRejectsDirectory()
    {
        using var sandbox = new PluginSandbox();
        sandbox.WriteRawManifest("{ broken");

        var item = Assert.Single(PluginDiscovery.Discover([sandbox.PluginsRoot], Environment));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.ManifestInvalid, item.ErrorCode);
    }

    [Fact]
    public void DotAndBuildDirectoriesAreIgnored()
    {
        using var sandbox = new PluginSandbox();
        var hidden = Path.Combine(sandbox.PluginsRoot, ".hidden");
        var bin = Path.Combine(sandbox.PluginsRoot, "bin");
        Directory.CreateDirectory(hidden);
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(hidden, "plugin.json"), "{}");
        File.WriteAllText(Path.Combine(bin, "plugin.json"), "{}");

        var items = PluginDiscovery.Discover([sandbox.PluginsRoot], Environment);

        Assert.Empty(items);
    }

    [Fact]
    public void DuplicateCommandContributionIsRejected()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddPlugin(
            "first-command",
            "TestPlugins.GoodPlugin",
            "test.first",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.shared.run", "Plugin.Test.Shared")]);
        sandbox.AddPlugin(
            "second-command",
            "TestPlugins.GoodPlugin",
            "test.second",
            manifestVersion: 2,
            activation: ["onDemand"],
            contributions: [("commands", "test.shared.run", "Plugin.Test.Shared")]);

        var items = PluginDiscovery.Discover([sandbox.PluginsRoot], Environment);

        Assert.Single(items, item => item.IsValid);
        var duplicate = Assert.Single(items, item => !item.IsValid);
        Assert.Equal(PluginErrorCodes.DuplicateId, duplicate.ErrorCode);
    }

    [Fact]
    public void MissingRootIsSkipped()
    {
        using var sandbox = new PluginSandbox();
        var missing = Path.Combine(sandbox.DataRoot, "does-not-exist");

        var items = PluginDiscovery.Discover([missing, sandbox.PluginsRoot], Environment);

        Assert.Empty(items);
    }
}
