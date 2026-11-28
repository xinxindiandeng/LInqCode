using System.IO.Compression;
using LinqCode.Runtime.Updates;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>更新暂存：解压、zip-slip 防护与 previous/current 指针。</summary>
public sealed class UpdateInstallerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-update-" + Guid.NewGuid().ToString("N"));

    public UpdateInstallerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void InstallExtractsPackageAndSwitchesPointers()
    {
        var first = CreatePackage("1.0.0", ("app/LinqCode.exe", "v1"));
        var firstDir = UpdateInstaller.Install(first, "1.0.0", _dir);

        Assert.Equal("v1", File.ReadAllText(Path.Combine(firstDir, "app", "LinqCode.exe")));
        Assert.Equal("1.0.0", UpdateInstaller.ReadPointer(_dir, UpdateInstaller.CurrentPointer));

        var second = CreatePackage("1.1.0", ("app/LinqCode.exe", "v2"));
        UpdateInstaller.Install(second, "1.1.0", _dir);

        Assert.Equal("1.1.0", UpdateInstaller.ReadPointer(_dir, UpdateInstaller.CurrentPointer));
        Assert.Equal("1.0.0", UpdateInstaller.ReadPointer(_dir, UpdateInstaller.PreviousPointer));
    }

    [Fact]
    public void InstallRejectsEntriesOutsideTarget()
    {
        var package = Path.Combine(_dir, "evil.zip");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../escaped.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("nope");
        }

        Assert.Throws<InvalidDataException>(() => UpdateInstaller.Install(package, "2.0.0", _dir));
        Assert.False(File.Exists(Path.Combine(_dir, "escaped.txt")));
    }

    [Fact]
    public void InstallRejectsInvalidVersion()
    {
        var package = CreatePackage("1.0.0", ("a.txt", "x"));

        Assert.Throws<ArgumentException>(() => UpdateInstaller.Install(package, "..\\evil", _dir));
    }

    [Fact]
    public void FirstInstallUsesRunningVersionAsPreviousAndCopiesConfig()
    {
        var package = CreatePackage("2.0.0", ("LinqCode.exe", "v2"));
        var configSource = Path.Combine(_dir, "config-source");
        Directory.CreateDirectory(configSource);
        File.WriteAllText(Path.Combine(configSource, "updates.json"), """{ "githubRepo": "owner/repo" }""");

        var versionDirectory = UpdateInstaller.Install(
            package,
            "2.0.0",
            _dir,
            previousVersion: "1.0.0",
            configSourceDirectory: configSource);

        Assert.Equal("1.0.0", UpdateInstaller.ReadPointer(_dir, UpdateInstaller.PreviousPointer));
        Assert.Equal("2.0.0", UpdateInstaller.ReadPointer(_dir, UpdateInstaller.CurrentPointer));
        Assert.True(File.Exists(Path.Combine(versionDirectory, "updates.json")));
    }

    private string CreatePackage(string version, params (string Path, string Content)[] files)
    {
        var path = Path.Combine(_dir, $"package-{version}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in files)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return path;
    }
}
