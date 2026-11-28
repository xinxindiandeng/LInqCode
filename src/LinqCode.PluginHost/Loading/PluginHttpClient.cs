using System.Net;
using System.Net.Sockets;
using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace LinqCode.PluginHost.Loading;

/// <summary>
/// 插件 HTTP 出口：需 network 权限，拒绝非 http/https、私网、回环与元数据地址。
/// 域名先解析再校验，避免以主机名绕过地址检查。
/// </summary>
internal sealed class PluginHttpClient : IPluginHttpClient
{
    /// <summary>
    /// 共享出口：连接时用 <see cref="SocketsHttpHandler.ConnectCallback"/> 复检。
    /// 校验阶段解析一次 DNS，真正连接时 HttpClient 会再解析一次——短 TTL 域名可在
    /// 两次解析间切到私网地址（DNS rebinding 绕过 <see cref="EnsureAllowedAsync"/>）。
    /// 回调里连接只使用「刚校验过的地址」，消灭第二次解析。
    /// </summary>
    private static readonly HttpClient SharedClient = new(CreateGuardedHandler())
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    private static SocketsHttpHandler CreateGuardedHandler()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            var host = context.DnsEndPoint.Host;
            var addresses = IPAddress.TryParse(host, out var literal)
                ? new[] { literal }
                : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0 || addresses.Any(IsBlocked))
            {
                throw new PluginPermissionException(
                    "network",
                    $"主机 {host} 在连接时解析到私网地址（可能的 DNS rebinding）");
            }

            Exception? lastError = null;
            foreach (var address in addresses)
            {
                if (IsBlocked(address))
                {
                    continue;
                }

                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true,
                };
                try
                {
                    await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken)
                        .ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (Exception ex) when (ex is SocketException && !cancellationToken.IsCancellationRequested)
                {
                    socket.Dispose();
                    lastError = ex;
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }

            throw lastError ?? new PluginPermissionException("network", $"主机 {host} 没有可用地址");
        };
        return handler;
    }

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
