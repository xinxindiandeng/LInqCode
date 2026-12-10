using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    // 服务索引查询：取版本列表、解析作者字段（两种 feed 的 JSON 形态不同）。
    private async Task<string[]> FetchVersionsAsync(string packageId, CancellationToken cancellationToken)
    {
        var relative = packageId.ToLowerInvariant() + "/index.json";
        var reasons = new List<string>(_sources.Count);
        foreach (var source in _sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await FetchVersionsFromAsync(new Uri(source, relative), packageId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SourceUnavailableException ex)
            {
                reasons.Add($"{source.Host}：{ex.Message}");
            }
        }

        throw new NuGetRestoreException(
            $"包 {packageId} 在所有包源上都不存在（{string.Join("；", reasons)}）。");
    }

    private async Task<string[]> FetchVersionsFromAsync(
        Uri url,
        string packageId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new SourceUnavailableException($"没有这个包（HTTP 404，{url.AbsoluteUri}）");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SourceUnavailableException($"HTTP {(int)response.StatusCode}");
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
            throw new SourceUnavailableException($"连接失败：{ex.Message}", ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SourceUnavailableException("获取版本列表超时");
        }
    }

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
}
