using System.Globalization;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Localization;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>菜单行的显示名解析规则：本地化键 → 清单 name → 键名。</summary>
public sealed class PluginCommandMenuTests
{
    private static ILocalizer Local { get; } = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

    [Fact]
    public void LocalizedKeyWins()
    {
        var descriptor = new PluginCommandDescriptor("cmd", "plugin", "App.Title", null);

        Assert.Equal(Local["App.Title"], PluginCommandMenu.ResolveDisplay(descriptor, Local));
    }

    [Fact]
    public void MissingKeyFallsBackToManifestDisplayName()
    {
        var descriptor = new PluginCommandDescriptor("cmd", "plugin", "Plugin.Missing.Key", null)
        {
            DisplayName = "Run Named",
        };

        Assert.Equal("Run Named", PluginCommandMenu.ResolveDisplay(descriptor, Local));
    }

    [Fact]
    public void MissingKeyWithoutDisplayNameFallsBackToKeyItself()
    {
        var descriptor = new PluginCommandDescriptor("cmd", "plugin", "Plugin.Missing.Key", null);

        Assert.Equal("Plugin.Missing.Key", PluginCommandMenu.ResolveDisplay(descriptor, Local));
    }

    [Fact]
    public void BuildSkipsContributionsWithoutCommandDescriptor()
    {
        var contributions = new[]
        {
            new RegisteredContribution(
                "lp.diagnostics",
                new ModuleContribution(ContributionPoints.Driver, "sqlite"),
                new object()),
            new RegisteredContribution(
                "test.plugin",
                new ModuleContribution(ContributionPoints.Command, "test.plugin.run"),
                new PluginCommandDescriptor("test.plugin.run", "test.plugin", "App.Title", null)),
        };

        var entries = PluginCommandMenu.Build(contributions, Local);

        var entry = Assert.Single(entries);
        Assert.Equal("test.plugin.run", entry.CommandId);
        Assert.True(entry.IsAvailable);
    }

    [Fact]
    public void BuildOrdersByIdAndKeepsAvailability()
    {
        var contributions = new[]
        {
            new RegisteredContribution(
                "p",
                new ModuleContribution(ContributionPoints.Command, "b.second"),
                new PluginCommandDescriptor("b.second", "p", "App.Title", null) { IsAvailable = false }),
            new RegisteredContribution(
                "p",
                new ModuleContribution(ContributionPoints.Command, "a.first"),
                new PluginCommandDescriptor("a.first", "p", "App.Title", null)),
        };

        var entries = PluginCommandMenu.Build(contributions, Local);

        Assert.Equal(["a.first", "b.second"], entries.Select(entry => entry.CommandId).ToArray());
        Assert.False(entries[1].IsAvailable);
    }
}
