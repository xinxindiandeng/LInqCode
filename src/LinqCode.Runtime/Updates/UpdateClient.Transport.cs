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
    // 传输：手动跟随重定向（限定跳数）＋ 拒绝对内网/环回地址发请求。
    /// <summary>逐跳校验并跟随重定向；只放行 https 与公网地址。</summary>
    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            await EnsurePublicAsync(uri, cancellationToken).ConfigureAwait(false);

            var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308
                && response.Headers.Location is { } location)
            {
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                response.Dispose();
                continue;
            }

            return response;
        }

        throw new UpdateException("重定向次数过多。");
    }

    private static async Task EnsurePublicAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new UpdateException("更新只允许 https 地址。");
        }

        if (PublicEndpoint.IsBlockedHostName(uri.Host))
        {
            throw new UpdateException("更新地址不允许指向本机或元数据服务。");
        }

        var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(PublicEndpoint.IsBlockedAddress))
        {
            throw new UpdateException("更新地址解析到非公网地址。");
        }
    }
}
