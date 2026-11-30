using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using LinqCode.Abstractions.Net;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

public sealed partial class UpdateClient : IUpdateService
{
    // 下载：带字节上限的 GET、落盘、失败清残。上限与清理必须同片，否则会留下半截包。
    private async Task<string> GetStringAsync(Uri uri, long maxBytes, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException(DescribeStatus(response.StatusCode, "更新清单"));
        }

        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new InvalidDataException($"响应体过大（{length} 字节）。");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task DownloadToFileAsync(Uri uri, string path, long maxBytes, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException(DescribeStatus(response.StatusCode, "安装包"));
        }

        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new InvalidDataException($"安装包过大（{length} 字节）。");
        }

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidDataException("安装包超过大小上限。");
            }

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
