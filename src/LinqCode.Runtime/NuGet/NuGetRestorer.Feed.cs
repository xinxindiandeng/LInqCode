using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    // 服务索引查询：取版本列表、解析作者字段（两种 feed 的 JSON 形态不同）。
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
