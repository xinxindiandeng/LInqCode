using System.Net;
using System.Net.Sockets;
using Lp.Abstractions.Plugins;
using Lp.Extensibility;

namespace Lp.PluginHost.Loading;

/// <summary>
/// 插件 HTTP 出口：需 network 权限，拒绝非 http/https、私网、回环与元数据地址。
/// 域名先解析再校验，避免以主机名绕过地址检查。
/// </summary>
internal sealed class PluginHttpClient : IPluginHttpClient
{
    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
    })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    private readonly PluginPermissions _granted;

    public PluginHttpClient(PluginPermissions granted) => _granted = granted;

    public async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((_granted & PluginPermissions.Network) != PluginPermissions.Network)
        {
            throw new PluginPermissionException("network", "插件未获得 network 权限");
        }

        var uri = request.RequestUri ?? throw new ArgumentException("请求缺少 URI。", nameof(request));
        await EnsureAllowedAsync(uri, cancellationToken).ConfigureAwait(false);
        return await SharedClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public static async Task EnsureAllowedAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!uri.IsAbsoluteUri ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new PluginPermissionException("network", $"仅允许 http/https 请求：{uri}");
        }

        if (uri.IsLoopback || IsBlocked(uri.Host))
        {
            throw new PluginPermissionException("network", $"禁止访问本机或私网地址：{uri.Host}");
        }

        IPAddress[] addresses;
        if (IPAddress.TryParse(uri.Host, out var literal))
        {
            addresses = new[] { literal };
        }
        else
        {
            try
            {
                addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SocketException ex)
            {
                throw new PluginPermissionException("network", $"无法解析主机 {uri.Host}：{ex.Message}");
            }
        }

        if (addresses.Length == 0 || addresses.Any(IsBlocked))
        {
            throw new PluginPermissionException("network", $"禁止访问本机或私网地址：{uri.Host}");
        }
    }

    private static bool IsBlocked(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("metadata.google.internal", StringComparison.OrdinalIgnoreCase);

    private static bool IsBlocked(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] switch
            {
                0 or 10 or 127 => true,
                100 when bytes[1] >= 64 && bytes[1] <= 127 => true,
                169 when bytes[1] == 254 => true,
                172 when bytes[1] >= 16 && bytes[1] <= 31 => true,
                192 when bytes[1] == 168 => true,
                >= 224 => true,
                _ => false,
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Loopback) || address.Equals(IPAddress.IPv6None))
            {
                return true;
            }

            return (bytes[0] & 0xFE) == 0xFC || (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80);
        }

        return true;
    }
}
