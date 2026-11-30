using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    // 对外操作：搜索、列版本、按需下载、移除、列缓存。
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
}
