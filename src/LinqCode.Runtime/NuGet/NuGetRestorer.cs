using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Runtime.NuGet;

/// <summary>从 NuGet flat container 下载包并写入本地缓存；缓存命中时无需联网。</summary>
/// <remarks>
/// 【为什么是「一组源」而不是一个】源会缺东西：国内镜像普遍不提供 <c>.nupkg.sha512</c>，
/// 某些包只在 nuget.org 上有。只认单一源时，一次 404 就等于功能不可用
/// （实测 <c>#:package Newtonsoft.Json@13.0.3</c> 在镜像上被哈希校验挡死，而包本身 2.4 MB 下载正常）。
/// 多个源按顺序尝试，「这个源上没有」才继续下一个；一旦拿到包就不再换源。
/// </remarks>
public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    /// <summary>默认包源（flat container 布局）。</summary>
    public static Uri DefaultPackageSource { get; } = new("https://api.nuget.org/v3-flatcontainer/");

    private readonly NuGetCache _cache;
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly IReadOnlyList<Uri> _sources;
    private readonly Uri _searchSource;
    private readonly ILogger<NuGetRestorer> _logger;
    private int _disposed;

    /// <param name="cache">包缓存目录。</param>
    /// <param name="httpClient">外部 HttpClient；<see langword="null"/> 时自建一个。</param>
    /// <param name="packageSource">主包源；<see langword="null"/> 用 <see cref="DefaultPackageSource"/>。</param>
    /// <param name="searchSource">搜索服务地址。</param>
    /// <param name="additionalSources">备用包源，主源上「没有这个包」时按顺序尝试。</param>
    /// <param name="logger">日志；<see langword="null"/> 时静默（测试与无日志宿主）。</param>
    public NuGetRestorer(
        NuGetCache cache,
        HttpClient? httpClient = null,
        Uri? packageSource = null,
        Uri? searchSource = null,
        IReadOnlyList<Uri>? additionalSources = null,
        ILogger<NuGetRestorer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(cache);
        _cache = cache;

        var sources = new List<Uri>(1 + (additionalSources?.Count ?? 0))
        {
            NormalizeSource(packageSource ?? DefaultPackageSource),
        };
        foreach (var source in additionalSources ?? [])
        {
            var normalized = NormalizeSource(source);
            // 同一个源配两遍时只走一次：<c>NuGet.config</c> 里 &lt;clear/&gt; 之后又补回默认值，
            // 很容易叠出重复项，重复尝试只会让失败场景的等待时间翻倍。
            if (!sources.Contains(normalized))
            {
                sources.Add(normalized);
            }
        }

        _sources = sources;
        _searchSource = searchSource ?? new Uri("https://azuresearch-usnc.nuget.org/query");

        _ownsClient = httpClient is null;
        _client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _logger = logger ?? NullLogger<NuGetRestorer>.Instance;
    }

    public string TargetFramework { get; init; } = "net10.0";

    /// <summary>本次实际使用的源（主源在前）；诊断与测试用。</summary>
    public IReadOnlyList<Uri> Sources => _sources;

    /// <summary>按运行目录上找到的 <c>NuGet.config</c> 构造；没有配置时用默认源。</summary>
    /// <param name="cache">包缓存目录。</param>
    /// <param name="startDirectory">从哪里开始向上找配置；<see langword="null"/> 用程序目录。</param>
    /// <param name="httpClient">外部 HttpClient。</param>
    /// <param name="logger">日志；<see langword="null"/> 时静默。</param>
    public static NuGetRestorer FromConfig(
        NuGetCache cache,
        string? startDirectory = null,
        HttpClient? httpClient = null,
        ILogger<NuGetRestorer>? logger = null)
    {
        var sources = NuGetConfigSources.Load(startDirectory);
        return new NuGetRestorer(
            cache,
            httpClient,
            sources.Count > 0 ? sources[0] : null,
            searchSource: null,
            additionalSources: sources.Count > 1 ? [.. sources.Skip(1)] : null,
            logger: logger);
    }

    private static Uri NormalizeSource(Uri source) =>
        source.AbsoluteUri.EndsWith('/') ? source : new Uri(source.AbsoluteUri + "/");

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
