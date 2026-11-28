using LinqCode.Abstractions.Plugins;
using Xunit;

namespace LinqCode.PluginHost.Tests;

public sealed class ManifestTests
{
    private const string ValidJson = """
        {
          "id": "test.good",
          "name": "Good Plugin",
          "version": "1.0.0",
          "apiVersion": "1.0",
          "publisher": "Lp Tests",
          "description": "test plugin",
          "entryAssembly": "LinqCode.TestPlugins.dll",
          "entryType": "TestPlugins.GoodPlugin",
          "capabilities": ["commands", "dataContextDriver"],
          "permissions": ["fileRead", "network"],
          "requires": { "host": ">=1.0 <2.0", "runtime": "net10.0" }
        }
        """;

    [Fact]
    public void ParseReadsAllFields()
    {
        var manifest = PluginManifest.Parse(ValidJson);

        Assert.Equal("test.good", manifest.Id);
        Assert.Equal("Good Plugin", manifest.Name);
        Assert.Equal("1.0.0", manifest.Version);
        Assert.Equal(PluginCapabilities.Commands | PluginCapabilities.DataContextDriver, manifest.Capabilities);
        Assert.Equal(PluginPermissions.FileRead | PluginPermissions.Network, manifest.Permissions);
        Assert.True(manifest.IsApiCompatible(new Version(1, 5)));
        Assert.True(manifest.IsHostCompatible(new Version(1, 2, 0)));
        Assert.False(manifest.IsHostCompatible(new Version(2, 0, 0)));
    }

    [Fact]
    public void MissingFileIsPlg001()
    {
        using var sandbox = new PluginSandbox();
        var directory = Path.Combine(sandbox.PluginsRoot, "empty");
        Directory.CreateDirectory(directory);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Load(directory));

        Assert.Equal(PluginErrorCodes.ManifestInvalid, exception.Code);
    }

    [Fact]
    public void InvalidJsonIsPlg001()
    {
        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse("{ not json"));

        Assert.Equal(PluginErrorCodes.ManifestInvalid, exception.Code);
    }

    [Fact]
    public void MissingRequiredFieldIsPlg002()
    {
        var json = ValidJson.Replace("\"name\": \"Good Plugin\",", string.Empty, StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.ManifestField, exception.Code);
    }

    [Fact]
    public void BadVersionIsPlg003()
    {
        var json = ValidJson.Replace("\"1.0.0\"", "\"one\"", StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.VersionRange, exception.Code);
    }

    [Fact]
    public void UnknownCapabilityIsPlg002()
    {
        var json = ValidJson.Replace("\"commands\"", "\"teleport\"", StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.ManifestField, exception.Code);
    }

    [Fact]
    public void UnknownPermissionIsPlg009()
    {
        var json = ValidJson.Replace("\"fileRead\"", "\"billing\"", StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.Permission, exception.Code);
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("..\\evil.dll")]
    [InlineData("C:\\temp\\evil.dll")]
    [InlineData("/tmp/evil.dll")]
    public void EntryPathEscapeIsPlg017(string entryAssembly)
    {
        var json = ValidJson.Replace(
            "\"LinqCode.TestPlugins.dll\"",
            "\"" + entryAssembly.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"",
            StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.PathEscape, exception.Code);
    }

    [Fact]
    public void ResolveEntryPathStaysInsidePluginDirectory()
    {
        var manifest = PluginManifest.Parse(ValidJson);
        using var sandbox = new PluginSandbox();
        var directory = Path.Combine(sandbox.PluginsRoot, "good");
        Directory.CreateDirectory(directory);

        var entry = manifest.ResolveEntryPath(directory);

        Assert.StartsWith(directory, entry, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingRequiresHostIsPlg005()
    {
        var json = ValidJson.Replace(
            "\"requires\": { \"host\": \">=1.0 <2.0\", \"runtime\": \"net10.0\" }",
            "\"requires\": { \"runtime\": \"net10.0\" }",
            StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.HostVersion, exception.Code);
    }

    [Fact]
    public void BadDependencyRangeIsPlg012()
    {
        var json = ValidJson.Replace(
            "\"permissions\": [\"fileRead\", \"network\"],",
            "\"permissions\": [\"fileRead\"],\n  \"dependencies\": [ { \"id\": \"test.base\", \"version\": \"one\" } ],",
            StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.Dependency, exception.Code);
    }

    [Fact]
    public void V2ManifestReadsActivationAndContributions()
    {
        var manifest = PluginManifest.Parse(V2Json);

        Assert.Equal(2, manifest.ManifestVersion);
        Assert.Equal("assembly", manifest.Kind);
        Assert.Equal("idle", manifest.Unload);
        Assert.True(manifest.IsLazy);
        var command = Assert.Single(manifest.CommandContributions);
        Assert.Equal("test.lazy.insert", command.Id);
        Assert.Equal("Plugin.Test.Lazy", command.TextKey);
        Assert.True(manifest.DeclaresCommand("test.lazy.insert"));
    }

    [Fact]
    public void OnStartupV2ManifestIsNotLazy()
    {
        var manifest = PluginManifest.Parse(
            V2Json.Replace("\"onDemand\"", "\"onStartup\"", StringComparison.Ordinal));

        Assert.False(manifest.IsLazy);
    }

    [Fact]
    public void V1ManifestWithContributionsIsPlg002()
    {
        var json = ValidJson.Replace(
            "\"permissions\": [\"fileRead\", \"network\"],",
            "\"permissions\": [\"fileRead\"],\n  \"contributions\": [ { \"kind\": \"commands\", \"id\": \"test.good.insert\", \"textKey\": \"Plugin.Test.Insert\" } ],",
            StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.ManifestField, exception.Code);
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("ui")]
    [InlineData("toolWindow")]
    public void PluginUiContributionIsRejected(string kind)
    {
        var json = V2Json.Replace("\"commands\"", "\"" + kind + "\"", StringComparison.Ordinal);
        json = json.Replace("\"test.lazy.insert\"", "\"test.lazy.panel\"", StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.ManifestField, exception.Code);
    }

    [Fact]
    public void UnknownContributionKindIsPlg002()
    {
        var json = V2Json.Replace(
            "\"kind\": \"commands\"",
            "\"kind\": \"teleport\"",
            StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.ManifestField, exception.Code);
    }

    [Fact]
    public void OnCommandActivationTargetMustExist()
    {
        var json = V2Json.Replace("\"onDemand\"", "\"onCommand:test.lazy.missing\"", StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.ManifestField, exception.Code);
    }

    [Fact]
    public void V2CommandCapabilityRequiresContribution()
    {
        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(V2JsonWithoutContributions));

        Assert.Equal(PluginErrorCodes.ManifestField, exception.Code);
    }

    [Fact]
    public void ContributionCapabilityMustBeDeclared()
    {
        var json = V2Json.Replace(
            "\"capabilities\": [\"commands\"]",
            "\"capabilities\": [\"dataContextDriver\"]",
            StringComparison.Ordinal);

        var exception = Assert.Throws<PluginManifestException>(() => PluginManifest.Parse(json));

        Assert.Equal(PluginErrorCodes.Capability, exception.Code);
    }

    private const string V2Json = """
        {
          "manifestVersion": 2,
          "id": "test.lazy",
          "name": "Lazy Plugin",
          "version": "1.0.0",
          "apiVersion": "1.0",
          "kind": "assembly",
          "unload": "idle",
          "activation": ["onDemand"],
          "entryAssembly": "LinqCode.TestPlugins.dll",
          "entryType": "TestPlugins.GoodPlugin",
          "capabilities": ["commands"],
          "permissions": [],
          "contributions": [
            { "kind": "commands", "id": "test.lazy.insert", "textKey": "Plugin.Test.Lazy" }
          ],
          "requires": { "host": ">=1.0 <2.0", "runtime": "net10.0" }
        }
        """;

    private const string V2JsonWithoutContributions = """
        {
          "manifestVersion": 2,
          "id": "test.lazy",
          "name": "Lazy Plugin",
          "version": "1.0.0",
          "apiVersion": "1.0",
          "activation": ["onDemand"],
          "entryAssembly": "LinqCode.TestPlugins.dll",
          "entryType": "TestPlugins.GoodPlugin",
          "capabilities": ["commands"],
          "requires": { "host": ">=1.0 <2.0", "runtime": "net10.0" }
        }
        """;

    [Theory]
    [InlineData("*", "0.0.1", true)]
    [InlineData("1.0.0", "1.0.0", true)]
    [InlineData("1.0.0", "1.0.1", false)]
    [InlineData("^1.2.0", "1.9.9", true)]
    [InlineData("^1.2.0", "2.0.0", false)]
    [InlineData("^1.2.0", "1.1.9", false)]
    [InlineData(">=1.2.0 <2.0.0", "1.2.0", true)]
    [InlineData(">=1.2.0 <2.0.0", "2.0.0", false)]
    public void VersionRangeSatisfies(string range, string version, bool expected)
    {
        Assert.True(PluginVersionRange.TryParse(range, out var parsed));
        Assert.Equal(expected, parsed.IsSatisfiedBy(Version.Parse(version)));
    }

    [Theory]
    [InlineData("")]
    [InlineData(">=")]
    [InlineData("abc")]
    [InlineData("^x")]
    public void InvalidVersionRangeIsPlg003(string range)
    {
        Assert.False(PluginVersionRange.TryParse(range, out _));
        var exception = Assert.Throws<PluginManifestException>(() => PluginVersionRange.Parse(range));
        Assert.Equal(PluginErrorCodes.VersionRange, exception.Code);
    }
}
