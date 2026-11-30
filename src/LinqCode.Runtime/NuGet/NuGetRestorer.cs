using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

/// <summary>从 NuGet flat container 下载包并写入本地缓存；缓存命中时无需联网。</summary>
public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    private readonly NuGetCache _cache;
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly Uri _source;
    private readonly Uri _searchSource;
    private int _disposed;

    public NuGetRestorer(
        NuGetCache cache,
        HttpClient? httpClient = null,
        Uri? packageSource = null,
        Uri? searchSource = null)
    {
        ArgumentNullException.ThrowIfNull(cache);
        _cache = cache;
        _source = packageSource ?? new Uri("https://api.nuget.org/v3-flatcontainer/");
        _searchSource = searchSource ?? new Uri("https://azuresearch-usnc.nuget.org/query");
        if (!_source.AbsoluteUri.EndsWith('/'))
        {
            _source = new Uri(_source.AbsoluteUri + "/");
        }

        _ownsClient = httpClient is null;
        _client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    public string TargetFramework { get; init; } = "net10.0";

    public async Task<IReadOnlyList<string>> RestoreAsync(
        IReadOnlyList<PackageRef> packages,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var references = new List<string>();
        // 多包常见同一个依赖 DLL（EF Core 一套包互相引用几十个相同程序集）：
        // 线性 Contains 是 O(n²) 字符串比较，换成集合去重后仍保持首次出现顺序。
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in packages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resolved = await EnsureRestoredAsync(package, cancellationToken).ConfigureAwait(false);
            foreach (var path in _cache.GetReferencePaths(resolved, TargetFramework))
            {
                if (seen.Add(path))
                {
                    references.Add(path);
                }
            }
        }

        return references;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_ownsClient)
        {
            _client.Dispose();
        }
    }
}
