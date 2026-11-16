using Lp.Debugger.Dap;
using Xunit;

namespace Lp.Debugger.Tests;

public sealed class NetCoreDbgLocatorTests : IDisposable
{
    private static readonly string FileName = OperatingSystem.IsWindows() ? "netcoredbg.exe" : "netcoredbg";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "LpLocatorTests",
        Guid.NewGuid().ToString("N"));

    public NetCoreDbgLocatorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void ResolveUsesConfiguredDirectory()
    {
        var nested = Path.Combine(_root, "adapter");
        Directory.CreateDirectory(nested);
        var file = Path.Combine(nested, FileName);
        File.WriteAllText(file, string.Empty);

        Assert.Equal(Path.GetFullPath(file), NetCoreDbgLocator.Resolve(nested));
    }

    [Fact]
    public void ResolveUsesConfiguredExecutable()
    {
        var file = Path.Combine(_root, FileName);
        File.WriteAllText(file, string.Empty);

        Assert.Equal(Path.GetFullPath(file), NetCoreDbgLocator.Resolve(file));
    }

    [Fact]
    public void FindInExtensionRootPrefersCSharpExtensions()
    {
        var newerCSharp = CreateExtension("muhammad-sammy.csharp-2.0.0");
        var olderCSharp = CreateExtension("ms-dotnettools.csharp-1.0.0");
        var other = CreateExtension("someone.other-9.0.0");

        var found = NetCoreDbgLocator.FindInExtensionRoot(_root, FileName).ToArray();

        Assert.Equal(
            [
                AdapterPath(newerCSharp),
                AdapterPath(olderCSharp),
                AdapterPath(other),
            ],
            found);
    }

    [Fact]
    public void FindInExtensionRootIgnoresExtensionsWithoutAdapter()
    {
        Directory.CreateDirectory(Path.Combine(_root, "someone.other-1.0.0"));

        Assert.Empty(NetCoreDbgLocator.FindInExtensionRoot(_root, FileName));
    }

    [Fact]
    public void FindInExtensionRootReturnsEmptyForMissingRoot()
    {
        Assert.Empty(NetCoreDbgLocator.FindInExtensionRoot(Path.Combine(_root, "missing"), FileName));
    }

    private string CreateExtension(string name)
    {
        var directory = Path.Combine(_root, name);
        var adapter = Path.Combine(directory, ".debugger", "netcoredbg");
        Directory.CreateDirectory(adapter);
        File.WriteAllText(Path.Combine(adapter, FileName), string.Empty);
        return directory;
    }

    private static string AdapterPath(string extension) =>
        Path.Combine(extension, ".debugger", "netcoredbg", FileName);
}
