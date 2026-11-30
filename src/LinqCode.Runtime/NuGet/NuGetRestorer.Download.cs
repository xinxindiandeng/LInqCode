using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    // 下载与校验：下载、算哈希、对不上就删。三者必须同片——校验失败后不清理会留下坏包。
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
}
