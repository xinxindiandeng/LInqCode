using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.NuGet;
using LinqCode.Runtime.NuGet;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class NuGetTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-nuget-" + Guid.NewGuid().ToString("N"));

    public NuGetTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void ParserAcceptsAllDirectiveForms()
    {
        var comma = PackageReferenceParser.Parse("#r \"nuget: Newtonsoft.Json, 13.0.3\"");
        Assert.Equal("Newtonsoft.Json", comma.Id);
        Assert.Equal("13.0.3", comma.Version);

        var slash = PackageReferenceParser.Parse("nuget: Newtonsoft.Json/13.0.3");
        Assert.Equal(comma, slash);

        var at = PackageReferenceParser.Parse("#:package Newtonsoft.Json@13.0.3");
        Assert.Equal(comma, at);

        var noVersion = PackageReferenceParser.Parse("nuget: Newtonsoft.Json");
        Assert.Empty(noVersion.Version);
    }

    [Fact]
    public void ParserRejectsPlainAssemblyReferencesAndTraversal()
    {
        Assert.False(PackageReferenceParser.TryParse("#r \"System.Text.Json\"", out _));
        Assert.False(PackageReferenceParser.TryParse("nuget: ../evil, 1.0.0", out _));
        Assert.False(PackageReferenceParser.TryParse("", out _));
        Assert.Throws<FormatException>(() => PackageReferenceParser.Parse("nuget:  "));
    }

    [Fact]
    public void CacheSelectsHighestCompatibleFramework()
    {
        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        var package = new PackageRef("Sample.Pkg", "1.0.0");
        var nupkg = CreatePackage("Sample.Pkg", "1.0.0",
            ("lib/net48/net48.dll", "old"),
            ("lib/netstandard2.0/netstandard.dll", "std"),
            ("lib/net10.0/net10.dll", "new"));

        cache.Put(package, nupkg);

        Assert.True(cache.TryGet(package, out _));
        var paths = cache.GetReferencePaths(package, "net10.0");
        Assert.Equal("net10.dll", Path.GetFileName(Assert.Single(paths)));
    }

    [Fact]
    public void CachePrefersImplementationAssembliesForRuntimeLoading()
    {
        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        var package = new PackageRef("Ref.Pkg", "2.0.0");
        var nupkg = CreatePackage("Ref.Pkg", "2.0.0",
            ("lib/net10.0/impl.dll", "impl"),
            ("ref/netstandard2.0/contract.dll", "ref"));

        cache.Put(package, nupkg);

        var paths = cache.GetReferencePaths(package, "net10.0");
        Assert.Equal("impl.dll", Path.GetFileName(Assert.Single(paths)));
    }

    [Fact]
    public async Task RestorerDownloadsThenReusesCacheOffline()
    {
        const string PackageId = "sample.pkg";
        var online = new FakeNuGetHandler();
        var nupkg = CreatePackageBytes("sample.pkg", "1.1.0", ("lib/net10.0/sample.dll", "online"));
        online.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/index.json",
            Encoding.UTF8.GetBytes("""{"versions":["1.0.0","1.1.0","2.0.0-beta"]}"""));
        online.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/1.1.0/sample.pkg.1.1.0.nupkg",
            nupkg);
        online.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/1.1.0/sample.pkg.1.1.0.nupkg.sha512",
            Encoding.ASCII.GetBytes(Convert.ToBase64String(SHA512.HashData(nupkg))));

        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        using var restorer = new NuGetRestorer(
            cache,
            new HttpClient(online),
            new Uri("https://nuget.test/v3-flatcontainer/"));

        var references = await restorer.RestoreAsync([new PackageRef(PackageId, "1.*")], CancellationToken.None);

        Assert.Equal("sample.dll", Path.GetFileName(Assert.Single(references)));
        Assert.Equal(3, online.CallCount);
        Assert.Empty(Directory.GetFiles(Path.Combine(cache.Root, ".downloads")));

        var offline = new FakeNuGetHandler { FailAll = true };
        using var offlineRestorer = new NuGetRestorer(
            cache,
            new HttpClient(offline),
            new Uri("https://nuget.test/v3-flatcontainer/"));

        var cached = await offlineRestorer.RestoreAsync(
            [new PackageRef(PackageId, "1.1.0")],
            CancellationToken.None);

        Assert.Equal("sample.dll", Path.GetFileName(Assert.Single(cached)));
        Assert.Equal(0, offline.CallCount);
    }

    [Fact]
    public async Task RestorerReportsOfflineCacheMiss()
    {
        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        var handler = new FakeNuGetHandler { FailAll = true };
        using var restorer = new NuGetRestorer(
            cache,
            new HttpClient(handler),
            new Uri("https://nuget.test/v3-flatcontainer/"));

        var exception = await Assert.ThrowsAsync<NuGetRestoreException>(() =>
            restorer.RestoreAsync([new PackageRef("missing.pkg", "1.0.0")], CancellationToken.None));

        Assert.Contains("missing.pkg", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RestorerRejectsTamperedPackageHash()
    {
        var handler = new FakeNuGetHandler();
        var nupkg = CreatePackageBytes("sample.pkg", "1.1.0", ("lib/net10.0/sample.dll", "online"));
        handler.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/1.1.0/sample.pkg.1.1.0.nupkg",
            nupkg);
        handler.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/1.1.0/sample.pkg.1.1.0.nupkg.sha512",
            Encoding.ASCII.GetBytes(Convert.ToBase64String(SHA512.HashData("other"u8.ToArray()))));

        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        using var restorer = new NuGetRestorer(
            cache,
            new HttpClient(handler),
            new Uri("https://nuget.test/v3-flatcontainer/"));

        var exception = await Assert.ThrowsAsync<NuGetRestoreException>(() =>
            restorer.RestoreAsync([new PackageRef("sample.pkg", "1.1.0")], CancellationToken.None));

        Assert.Contains("SHA-512", exception.Message, StringComparison.Ordinal);
        Assert.False(cache.TryGet(new PackageRef("sample.pkg", "1.1.0"), out _));
        Assert.Empty(Directory.GetFiles(Path.Combine(cache.Root, ".downloads")));
    }

    [Fact]
    public void CacheRejectsDotPathSegments()
    {
        var cache = new NuGetCache(Path.Combine(_dir, "cache"));

        Assert.Throws<ArgumentException>(() => cache.GetPackageDirectory(new PackageRef("..", "1.0.0")));
        Assert.Throws<ArgumentException>(() => cache.GetPackageDirectory(new PackageRef("sample.pkg", "..")));
        Assert.Throws<ArgumentException>(() => cache.GetPackageDirectory(new PackageRef("sample.pkg", ".")));
    }

    [Fact]
    public void CacheRejectsZipSlipEntries()
    {
        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        var package = new PackageRef("Evil.Pkg", "1.0.0");
        var nupkg = CreatePackage("Evil.Pkg", "1.0.0", ("../escape.txt", "bad"));

        Assert.Throws<InvalidDataException>(() => cache.Put(package, nupkg));
        Assert.False(File.Exists(Path.Combine(_dir, "cache", "escape.txt")));
        Assert.False(File.Exists(Path.Combine(_dir, "escape.txt")));
    }

    [Fact]
    public void CacheRoundTripsPackageDirectory()
    {
        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        var package = new PackageRef("Round.Trip", "1.2.3");
        var nupkg = CreatePackage("Round.Trip", "1.2.3", ("lib/netstandard2.0/trip.dll", "ok"));

        var directory = cache.Put(package, nupkg);

        Assert.True(cache.TryGet(package, out var cachedDirectory));
        Assert.Equal(directory, cachedDirectory);
        Assert.Equal("trip.dll", Path.GetFileName(Assert.Single(cache.GetReferencePaths(package))));
    }

    [Fact]
    public async Task RestorerSearchesPackages()
    {
        var handler = new FakeNuGetHandler();
        handler.Add(
            "https://nuget.test/search?q=json&take=30&semVerLevel=2.0.0&prerelease=false",
            Encoding.UTF8.GetBytes(
                """{"data":[{"id":"Newtonsoft.Json","version":"13.0.3","description":"JSON for .NET","authors":["James","Others"]}]}"""));
        using var restorer = new NuGetRestorer(
            new NuGetCache(Path.Combine(_dir, "cache")),
            new HttpClient(handler),
            new Uri("https://nuget.test/v3-flatcontainer/"),
            new Uri("https://nuget.test/search"));

        var packages = await restorer.SearchAsync("json", CancellationToken.None);

        var package = Assert.Single(packages);
        Assert.Equal("Newtonsoft.Json", package.Id);
        Assert.Equal("13.0.3", package.Version);
        Assert.Equal("JSON for .NET", package.Description);
        Assert.Equal("James, Others", package.Authors);
    }

    [Fact]
    public async Task RestorerListsVersionsNewestFirst()
    {
        var handler = new FakeNuGetHandler();
        handler.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/index.json",
            Encoding.UTF8.GetBytes("""{"versions":["1.0.0","1.2.0","1.10.0"]}"""));
        using var restorer = new NuGetRestorer(
            new NuGetCache(Path.Combine(_dir, "cache")),
            new HttpClient(handler),
            new Uri("https://nuget.test/v3-flatcontainer/"));

        var versions = await restorer.GetVersionsAsync("sample.pkg", CancellationToken.None);

        Assert.Equal(["1.10.0", "1.2.0", "1.0.0"], versions);
    }

    [Fact]
    public async Task RestorerDownloadsListsAndRemovesCachedPackage()
    {
        var handler = new FakeNuGetHandler();
        var nupkg = CreatePackageBytes("sample.pkg", "1.1.0", ("lib/net10.0/sample.dll", "online"));
        handler.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/1.1.0/sample.pkg.1.1.0.nupkg",
            nupkg);
        handler.Add(
            "https://nuget.test/v3-flatcontainer/sample.pkg/1.1.0/sample.pkg.1.1.0.nupkg.sha512",
            Encoding.ASCII.GetBytes(Convert.ToBase64String(SHA512.HashData(nupkg))));
        using var restorer = new NuGetRestorer(
            new NuGetCache(Path.Combine(_dir, "cache")),
            new HttpClient(handler),
            new Uri("https://nuget.test/v3-flatcontainer/"));

        var resolved = await restorer.DownloadAsync(new PackageRef("sample.pkg", "1.1.0"), CancellationToken.None);

        Assert.Equal("1.1.0", resolved.Version);
        Assert.Equal("sample.pkg", Assert.Single(restorer.GetCachedPackages()).Id);
        Assert.True(await restorer.RemoveAsync(resolved, CancellationToken.None));
        Assert.Empty(restorer.GetCachedPackages());
        Assert.False(await restorer.RemoveAsync(resolved, CancellationToken.None));
    }
    [Fact]
    public async Task ConcurrentPutsKeepOneCompletePackageDirectory()
    {
        var cache = new NuGetCache(Path.Combine(_dir, "cache"));
        var package = new PackageRef("Race.Pkg", "1.0.0");
        var nupkg = CreatePackage("Race.Pkg", "1.0.0", ("lib/net10.0/race.dll", "payload"));

        using var stop = new CancellationTokenSource();
        // 模拟另一个文档正在读已装好的程序集：目录被删掉再搬回来时这里会立刻抛异常。
        var reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                if (cache.TryGet(package, out var installed))
                {
                    using var stream = new FileStream(
                        Path.Combine(installed, "lib", "net10.0", "race.dll"),
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read);
                    Assert.True(stream.Length > 0);
                }
            }
        });

        string[] directories;
        try
        {
            directories = await Task.WhenAll(
                Enumerable.Range(0, 16).Select(_ => Task.Run(() => cache.Put(package, nupkg))));
        }
        finally
        {
            // 失败路径也要停掉读线程，否则它会一直空转。
            await stop.CancelAsync();
        }

        await reader;

        Assert.All(directories, directory => Assert.Equal(directories[0], directory));
        Assert.True(cache.TryGet(package, out _));
    }

    private string CreatePackage(string id, string version, params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(_dir, id + "." + version + ".nupkg");
        File.WriteAllBytes(path, CreatePackageBytes(id, version, entries));
        return path;
    }

    private static byte[] CreatePackageBytes(string id, string version, params (string Path, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var nuspec = archive.CreateEntry(id + ".nuspec");
            using (var writer = new StreamWriter(nuspec.Open()))
            {
                writer.Write($"<package><metadata><id>{id}</id><version>{version}</version></metadata></package>");
            }

            foreach (var (path, content) in entries)
            {
                var entry = archive.CreateEntry(path);
                using var entryStream = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                entryStream.Write(bytes, 0, bytes.Length);
            }
        }

        return stream.ToArray();
    }

    private sealed class FakeNuGetHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _responses = new(StringComparer.OrdinalIgnoreCase);

        public int CallCount { get; private set; }

        public bool FailAll { get; init; }

        public void Add(string url, byte[] content) => _responses[url] = content;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            if (FailAll)
            {
                throw new HttpRequestException("offline");
            }

            var message = request.RequestUri is { } uri && _responses.TryGetValue(uri.AbsoluteUri, out var content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult(message);
        }
    }
}
