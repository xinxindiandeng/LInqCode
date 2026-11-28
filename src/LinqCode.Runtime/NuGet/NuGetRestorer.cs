using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

/// <summary>从 NuGet flat container 下载包并写入本地缓存；缓存命中时无需联网。</summary>
public sealed class NuGetRestorer : IPackageRestorer, IDisposable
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

    private async Task<PackageRef> EnsureRestoredAsync(PackageRef package, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(package.Id))
        {
            throw new NuGetRestoreException("包标识不能为空。");
        }

        var resolved = NeedsVersionResolution(package.Version)
            ? new PackageRef(package.Id, await ResolveVersionAsync(package, cancellationToken).ConfigureAwait(false))
            : package;

        if (_cache.TryGet(resolved, out _))
        {
            return resolved;
        }

        var nupkg = await DownloadPackageAsync(resolved, cancellationToken).ConfigureAwait(false);
        try
        {
            _cache.Put(resolved, nupkg);
        }
        finally
        {
            if (File.Exists(nupkg))
            {
                File.Delete(nupkg);
            }
        }

        return resolved;
    }

    private static bool NeedsVersionResolution(string version) =>
        version.Length == 0
        || version == "*"
        || version.EndsWith(".*", StringComparison.Ordinal)
        || version.StartsWith('[') || version.StartsWith('(');

    private async Task<string> ResolveVersionAsync(PackageRef package, CancellationToken cancellationToken)
    {
        var spec = package.Version.Trim();
        if (spec.StartsWith('[') || spec.StartsWith('('))
        {
            throw new NuGetRestoreException($"包 {package.Id} 使用了暂不支持的版本范围“{spec}”，请改为精确版本或 1.*。");
        }

        var versions = await FetchVersionsAsync(package.Id, cancellationToken).ConfigureAwait(false);
        var stable = versions.Where(version => !version.Contains('-', StringComparison.Ordinal)).ToArray();
        var candidates = stable.Length > 0 ? stable : versions;

        if (spec is "" or "*")
        {
            return candidates.Max(NuGetVersionComparer.Instance)
                ?? throw new NuGetRestoreException($"包 {package.Id} 没有可用版本。");
        }

        if (spec.EndsWith(".*", StringComparison.Ordinal))
        {
            var prefix = spec[..^1];
            return candidates
                .Where(version => version.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Max(NuGetVersionComparer.Instance)
                ?? throw new NuGetRestoreException($"包 {package.Id} 没有匹配 {spec} 的版本。");
        }

        return spec;
    }

    private async Task<string[]> FetchVersionsAsync(string packageId, CancellationToken cancellationToken)
    {
        var url = new Uri(_source, packageId.ToLowerInvariant() + "/index.json");
        try
        {
            using var response = await _client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new NuGetRestoreException($"无法获取 {packageId} 的版本列表（HTTP {(int)response.StatusCode}）。");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!document.RootElement.TryGetProperty("versions", out var versionsElement))
            {
                throw new NuGetRestoreException($"包 {packageId} 的版本列表缺少 versions 字段。");
            }

            return versionsElement.EnumerateArray()
                .Select(element => element.GetString())
                .Where(version => !string.IsNullOrWhiteSpace(version))
                .Select(version => version!)
                .ToArray();
        }
        catch (HttpRequestException ex)
        {
            throw new NuGetRestoreException($"包 {packageId} 未缓存，且无法访问 NuGet 源：{ex.Message}", ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NuGetRestoreException($"获取包 {packageId} 版本列表超时。");
        }
    }

    private async Task<string> DownloadPackageAsync(PackageRef package, CancellationToken cancellationToken)
    {
        var id = package.Id.ToLowerInvariant();
        var version = package.Version.ToLowerInvariant();
        var url = new Uri(_source, $"{id}/{version}/{id}.{version}.nupkg");

        var downloads = Path.Combine(_cache.Root, ".downloads");
        Directory.CreateDirectory(downloads);
        var path = Path.Combine(downloads, Guid.NewGuid().ToString("N") + ".nupkg");

        try
        {
            using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new NuGetRestoreException(
                    $"下载包 {package} 失败（HTTP {(int)response.StatusCode}）。请检查包名/版本或网络。");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (var file = new FileStream(
                             path,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 81920,
                             useAsync: true))
            {
                await stream.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }

            await VerifyPackageHashAsync(id, version, path, package, cancellationToken).ConfigureAwait(false);
            return path;
        }
        catch (HttpRequestException ex)
        {
            TryDelete(path);
            throw new NuGetRestoreException($"包 {package} 未缓存，且无法联网下载：{ex.Message}", ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryDelete(path);
            throw new NuGetRestoreException($"下载包 {package} 超时。");
        }
        catch
        {
            // 哈希校验失败等异常由调用方上报，临时文件不能留在缓存目录里。
            TryDelete(path);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 校验 flat container 提供的 .sha512（base64）。源未提供哈希时拒绝使用下载结果：
    /// 少了这一步，被劫持的源或代理可以直接替换包内容。
    /// </summary>
    private async Task VerifyPackageHashAsync(
        string id,
        string version,
        string path,
        PackageRef package,
        CancellationToken cancellationToken)
    {
        var hashUrl = new Uri(_source, $"{id}/{version}/{id}.{version}.nupkg.sha512");
        string expectedText;
        try
        {
            using var response = await _client.GetAsync(hashUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new NuGetRestoreException(
                    $"无法校验包 {package}：源未提供 .sha512（HTTP {(int)response.StatusCode}）。");
            }

            expectedText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new NuGetRestoreException($"无法获取包 {package} 的 SHA-512：{ex.Message}", ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NuGetRestoreException($"校验包 {package} 的 SHA-512 超时。");
        }

        byte[] expected;
        try
        {
            // 不同源的响应可能带引号或换行，按 base64 负载处理。
            expected = Convert.FromBase64String(expectedText.Trim().Trim('"'));
        }
        catch (FormatException ex)
        {
            throw new NuGetRestoreException($"包 {package} 的 SHA-512 响应不是合法的 base64。", ex);
        }

        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);
        var actual = await SHA512.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            throw new NuGetRestoreException($"包 {package} 的 SHA-512 校验失败，下载内容可能被篡改，已丢弃。");
        }
    }

    public async Task<IReadOnlyList<NuGetPackageInfo>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var url = new Uri(
            _searchSource,
            "?q=" + Uri.EscapeDataString((query ?? string.Empty).Trim()) + "&take=30&semVerLevel=2.0.0&prerelease=false");
        try
        {
            using var response = await _client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new NuGetRestoreException($"查询 NuGet 包失败（HTTP {(int)response.StatusCode}）。");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!document.RootElement.TryGetProperty("data", out var data))
            {
                return [];
            }

            var packages = new List<NuGetPackageInfo>();
            foreach (var item in data.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                packages.Add(new NuGetPackageInfo(
                    id,
                    item.TryGetProperty("version", out var versionElement) ? versionElement.GetString() ?? string.Empty : string.Empty,
                    item.TryGetProperty("description", out var descriptionElement) ? descriptionElement.GetString() : null,
                    ReadAuthors(item)));
            }

            return packages;
        }
        catch (HttpRequestException ex)
        {
            throw new NuGetRestoreException($"无法访问 NuGet 搜索服务：{ex.Message}", ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NuGetRestoreException("查询 NuGet 包超时。");
        }
    }

    public async Task<IReadOnlyList<string>> GetVersionsAsync(string packageId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var versions = await FetchVersionsAsync(packageId, cancellationToken).ConfigureAwait(false);
        return versions.OrderByDescending(version => version, NuGetVersionComparer.Instance).ToArray();
    }

    public async Task<PackageRef> DownloadAsync(PackageRef package, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(package);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return await EnsureRestoredAsync(package, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> RemoveAsync(PackageRef package, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(package);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return Task.FromResult(_cache.Remove(package));
    }

    public IReadOnlyList<PackageRef> GetCachedPackages() => _cache.ListPackages();

    private static string? ReadAuthors(JsonElement item)
    {
        if (!item.TryGetProperty("authors", out var authors))
        {
            return null;
        }

        if (authors.ValueKind == JsonValueKind.String)
        {
            return authors.GetString();
        }

        return authors.ValueKind == JsonValueKind.Array
            ? string.Join(
                ", ",
                authors.EnumerateArray()
                    .Select(author => author.GetString())
                    .Where(author => !string.IsNullOrWhiteSpace(author)))
            : null;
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

public sealed class NuGetRestoreException : Exception
{
    public NuGetRestoreException(string message)
        : base(message)
    {
    }

    public NuGetRestoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>semver 子集比较：数字段逐位比较，稳定版高于预发布版。</summary>
internal sealed class NuGetVersionComparer : IComparer<string>
{
    public static readonly NuGetVersionComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var left = Parse(x);
        var right = Parse(y);

        for (var i = 0; i < Math.Max(left.Core.Length, right.Core.Length); i++)
        {
            var l = i < left.Core.Length ? left.Core[i] : 0;
            var r = i < right.Core.Length ? right.Core[i] : 0;
            if (l != r)
            {
                return l.CompareTo(r);
            }
        }

        if (left.Pre is null)
        {
            return right.Pre is null ? 0 : 1;
        }

        if (right.Pre is null)
        {
            return -1;
        }

        var leftParts = left.Pre.Split('.');
        var rightParts = right.Pre.Split('.');
        for (var i = 0; i < Math.Max(leftParts.Length, rightParts.Length); i++)
        {
            if (i >= leftParts.Length)
            {
                return -1;
            }

            if (i >= rightParts.Length)
            {
                return 1;
            }

            var lp = leftParts[i];
            var rp = rightParts[i];
            var ln = int.TryParse(lp, out var lnValue);
            var rn = int.TryParse(rp, out var rnValue);
            var result = (ln, rn) switch
            {
                (true, true) => lnValue.CompareTo(rnValue),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.Compare(lp, rp, StringComparison.OrdinalIgnoreCase),
            };

            if (result != 0)
            {
                return result;
            }
        }

        return 0;
    }

    private static (int[] Core, string? Pre) Parse(string version)
    {
        var text = version.Trim();
        var plus = text.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            text = text[..plus];
        }

        var dash = text.IndexOf('-', StringComparison.Ordinal);
        var pre = dash >= 0 ? text[(dash + 1)..] : null;
        var coreText = dash >= 0 ? text[..dash] : text;
        var core = coreText.Split('.').Select(part => int.TryParse(part, out var value) ? value : 0).ToArray();
        return (core, pre);
    }
}
