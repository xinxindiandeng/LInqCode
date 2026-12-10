using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;
using Microsoft.Extensions.Logging;

namespace LinqCode.Runtime.NuGet;

public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    // 下载与校验：按源顺序尝试；一旦某个源给出了包，就不再看后面的源。
    private async Task<string> DownloadPackageAsync(PackageRef package, CancellationToken cancellationToken)
    {
        var id = package.Id.ToLowerInvariant();
        var version = package.Version.ToLowerInvariant();

        var downloads = Path.Combine(_cache.Root, ".downloads");
        Directory.CreateDirectory(downloads);
        var path = Path.Combine(downloads, Guid.NewGuid().ToString("N") + ".nupkg");

        var reasons = new List<string>(_sources.Count);
        foreach (var source in _sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await DownloadFromSourceAsync(source, id, version, path, package, cancellationToken).ConfigureAwait(false);
                return path;
            }
            catch (SourceUnavailableException ex)
            {
                // 这个源给不了：不存在、连不上、超时、5xx 都算。留下的半截文件必须清掉，
                // 否则下一个源的 FileStream(CreateNew) 会撞上它。
                TryDelete(path);
                reasons.Add($"{source.Host}：{ex.Message}");
            }
            catch
            {
                // 哈希不匹配、磁盘写失败：这是「真的出错了」，换源重试只会把同一个问题拖长。
                TryDelete(path);
                throw;
            }
        }

        throw new NuGetRestoreException(
            $"下载包 {package} 失败：所有包源都不可用（{string.Join("；", reasons)}）。");
    }

    private async Task DownloadFromSourceAsync(
        Uri source,
        string id,
        string version,
        string path,
        PackageRef package,
        CancellationToken cancellationToken)
    {
        var url = new Uri(source, $"{id}/{version}/{id}.{version}.nupkg");
        try
        {
            using var response = await _client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new SourceUnavailableException($"没有这个版本（HTTP 404，{url.AbsoluteUri}）");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SourceUnavailableException($"HTTP {(int)response.StatusCode}");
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
        }
        catch (HttpRequestException ex)
        {
            throw new SourceUnavailableException($"连接失败：{ex.Message}", ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SourceUnavailableException("下载超时");
        }

        // 哈希从「给出这个包的那个源」取：不同源的包内容可能不同，拿 A 源的哈希校验 B 源的包
        // 只会得到一次必然失败的校验。
        await VerifyPackageHashAsync(source, id, version, path, package, cancellationToken).ConfigureAwait(false);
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

    /// <summary>「源没给哈希」这条告警的唯一出口。</summary>
    /// <remarks>
    /// 【为什么是 Warning 而不是 Debug】跳过的是一次完整性校验：功能可用，但少了一道验证。
    /// 事后追查「这个包到底有没有校验过」只能靠这条记录；而发布版里
    /// <c>Debug.WriteLine</c> 不流向任何持久化通道，写在那里等于没写。
    /// <para>
    /// 【为什么三种原因合并成一条】HTTP 非 2xx / 连不上 / 超时，对用户是同一件事 ——
    /// 这个源给不了哈希。分别开三个事件号只会让查询日志时多写三个过滤条件。
    /// </para>
    /// </remarks>
    private void LogHashSkipped(Uri source, PackageRef package, string reason) =>
        _logger.LogWarning(
            "包 {PackageId} {Version} 来自 {Source} 的 .nupkg.sha512 不可用（{Reason}），本次跳过完整性校验。",
            package.Id,
            package.Version,
            source.AbsoluteUri,
            reason);

    /// <summary>
    /// 校验 flat container 提供的 .sha512（base64）；源没提供时跳过校验并使用已下载的包。
    /// </summary>
    /// <remarks>
    /// 【为什么「没哈希」不能当失败】<c>.nupkg.sha512</c> 在 NuGet 协议里不是必需的：
    /// 国内镜像普遍不提供（实测 <c>nuget.azure.cn</c> 对 Newtonsoft.Json/13.0.3 返回 404，
    /// 而同目录的 <c>.nupkg</c> 是 200 / 2,441,966 字节）。把它当硬性前提的结果是
    /// 「包下好了、功能却用不了」—— 用户看到的是「无法校验包」，很难联想到是镜像少文件。
    /// NuGet 官方客户端本身也不强制要求这个文件。
    /// <para>
    /// 【什么是不可妥协的】一旦源给了哈希，就必须逐字节对上：不符说明下载内容被改过，
    /// 立刻丢弃并终止（不回落到别的源 —— 回落会把一次安全告警变成一个安静的成功）。
    /// 传输层的完整性与「哈希文件在不在」是两件事，分别由 HTTPS 与这段代码负责。
    /// </para>
    /// </remarks>
    private async Task VerifyPackageHashAsync(
        Uri source,
        string id,
        string version,
        string path,
        PackageRef package,
        CancellationToken cancellationToken)
    {
        var hashUrl = new Uri(source, $"{id}/{version}/{id}.{version}.nupkg.sha512");
        string? expectedText = null;
        try
        {
            using var response = await _client.GetAsync(hashUrl, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                expectedText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                LogHashSkipped(source, package, $"源返回 HTTP {(int)response.StatusCode}");
            }
        }
        catch (HttpRequestException ex)
        {
            LogHashSkipped(source, package, "取哈希时连接失败：" + ex.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogHashSkipped(source, package, "取哈希超时");
        }

        if (expectedText is null)
        {
            return;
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
