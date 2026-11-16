using System.Net;
using System.Net.Sockets;

namespace Lp.AI.Mcp;

/// <summary>MCP 端点校验：拒绝元数据/链路本地地址，远程明文 HTTP 一律拒绝。</summary>
internal static class McpEndpointGuard
{
    public static Uri Validate(string endpoint)
    {
        if (!Uri.TryCreate((endpoint ?? string.Empty).Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException("MCP 端点必须是不含用户信息的 http/https 地址。");
        }

        if (IsMetadataHost(uri.Host) || IsUnsafeAddress(uri))
        {
            throw new InvalidOperationException("MCP 端点指向本机元数据或不可路由地址，已拒绝。");
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !IsLoopbackHost(uri.Host))
        {
            throw new InvalidOperationException("远程 MCP 端点必须使用 https；明文 http 只允许本机回环地址。");
        }

        return uri;
    }

    private static bool IsMetadataHost(string host) =>
        host.Equals("metadata.google.internal", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("metadata", StringComparison.OrdinalIgnoreCase);

    private static bool IsLoopbackHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));

    private static bool IsUnsafeAddress(Uri uri)
    {
        if (!IPAddress.TryParse(uri.DnsSafeHost, out var address))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.Equals(IPAddress.IPv6Any) ||
                address.Equals(IPAddress.IPv6None) ||
                address.IsIPv6LinkLocal ||
                address.IsIPv6Multicast;
        }

        var bytes = address.GetAddressBytes();
        return bytes[0] is 0 or >= 224 ||
            (bytes[0] == 169 && bytes[1] == 254);
    }
}