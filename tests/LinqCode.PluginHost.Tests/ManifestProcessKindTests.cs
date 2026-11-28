using LinqCode.Abstractions.Plugins;
using LinqCode.PluginHost.Discovery;
using Xunit;

namespace LinqCode.PluginHost.Tests;

/// <summary>kind=process 的清单契约：入口可执行文件、权限、能力边界与 v1 兼容。</summary>
public sealed class ManifestProcessKindTests
{
    private const string ProcessJson = """
        {
          "manifestVersion": 2,
          "id": "test.process",
          "name": "Process Plugin",
          "version": "1.0.0",
          "apiVersion": "1.0",
          "kind": "process",
          "unload": "manual",
          "activation": ["onDemand"],
          "entryExecutable": "tool/TestPlugin.exe",
          "capabilities": ["commands"],
          "permissions": ["process"],
          "contributions": [
            { "kind": "commands", "id": "echo", "textKey": "Plugin.Process.Echo" }
          ],
          "requires": { "host": ">=1.0 <2.0", "runtime": "net10.0" }
        }
        """;

    [Fact]
    public void ParseReadsProcessEntry()
    {
        var manifest = PluginManifest.Parse(ProcessJson);

        Assert.True(manifest.IsProcess);
        Assert.Equal("tool/TestPlugin.exe", manifest.EntryExecutable);
        Assert.Equal(string.Empty, manifest.EntryAssembly);
        Assert.Equal(PluginPermissions.Process, manifest.Permissions);
    }

    [Fact]
    public void ProcessWithoutEntryExecutableIsPlg002()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"entryExecutable\": \"tool/TestPlugin.exe\",",
                string.Empty,
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.ManifestField, error.Code);
        Assert.Contains("entryExecutable", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcessDeclaringEntryAssemblyIsPlg002()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"entryExecutable\": \"tool/TestPlugin.exe\",",
                "\"entryExecutable\": \"tool/TestPlugin.exe\", \"entryAssembly\": \"Plugin.dll\",",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.ManifestField, error.Code);
    }

    [Fact]
    public void ProcessWithoutProcessPermissionIsPlg009()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"permissions\": [\"process\"]",
                "\"permissions\": []",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.Permission, error.Code);
    }

    [Fact]
    public void ProcessWithDriverCapabilityIsPlg008()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"capabilities\": [\"commands\"]",
                "\"capabilities\": [\"commands\", \"dataContextDriver\"]",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.Capability, error.Code);
    }

    [Fact]
    public void ProcessRequiresManifestVersionTwo()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"manifestVersion\": 2",
                "\"manifestVersion\": 1",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.ManifestField, error.Code);
        Assert.Contains("manifestVersion", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../escape.exe")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    [InlineData("/usr/bin/sh")]
    public void ProcessExecutableMustStayInsidePluginDirectory(string executable)
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"entryExecutable\": \"tool/TestPlugin.exe\"",
                $"\"entryExecutable\": \"{executable.Replace("\\", "\\\\", StringComparison.Ordinal)}\"",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.PathEscape, error.Code);
    }

    [Fact]
    public void ProcessExecutableCannotBeDll()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"entryExecutable\": \"tool/TestPlugin.exe\"",
                "\"entryExecutable\": \"Plugin.dll\"",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.ManifestField, error.Code);
    }

    [Fact]
    public void UnknownKindIsPlg002()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"kind\": \"process\"",
                "\"kind\": \"wasi\"",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.ManifestField, error.Code);
    }

    [Fact]
    public void AssemblyKindStillRequiresEntryAssembly()
    {
        var error = Assert.Throws<PluginManifestException>(() =>
            PluginManifest.Parse(ProcessJson.Replace(
                "\"kind\": \"process\"",
                "\"kind\": \"assembly\"",
                StringComparison.Ordinal)));

        Assert.Equal(PluginErrorCodes.ManifestField, error.Code);
        Assert.Contains("entryAssembly", error.Message, StringComparison.Ordinal);
    }

    /// <summary>样例清单必须能通过同一套校验，否则示例会把作者引向 PLG002/PLG009。</summary>
    [Fact]
    public void SampleProcessManifestIsValid()
    {
        var path = FindSampleManifest();
        var manifest = PluginManifest.Load(Path.GetDirectoryName(path)!);

        Assert.True(manifest.IsProcess);
        Assert.Equal("sample.process-command", manifest.Id);
        Assert.Equal("Sample.ProcessCommand.exe", manifest.EntryExecutable);
        Assert.Equal(PluginPermissions.Process, manifest.Permissions);
        Assert.Single(manifest.CommandContributions);
        Assert.True(manifest.IsLazy);
    }

    [Fact]
    public void DiscoveryRejectsMissingProcessExecutableAsPlg006()
    {
        using var sandbox = new PluginSandbox();
        sandbox.AddProcessPlugin(
            "proc",
            "test.process",
            PluginSandbox.ProcessPluginCommands,
            entryExecutable: "missing-tool.exe");

        var item = PluginDiscovery.Inspect(
            System.IO.Path.Combine(sandbox.PluginsRoot, "proc"),
            PluginHostEnvironment.Default);

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.EntryMissing, item.ErrorCode);
    }

    private static string FindSampleManifest()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "samples",
                "plugins",
                "Sample.ProcessCommand",
                "plugin.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("未找到进程插件样例清单");
    }
}
