using System.Net;
using LinqCode.AI.Safety;

namespace LinqCode.AI.Mcp;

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

        // 回环地址已在上游按「本地 MCP server 合法」放行；这里复用 AI 端点的私网/保留判定，
        // 补上此前漏掉的 10/8、172.16/12、192.168/16、100.64/10、组播与文档地址。
        // 与 EndpointValidator 共用一份实现，避免两套判定再次漂移。
        return EndpointValidator.IsPrivateOrReserved(address);
    }
}