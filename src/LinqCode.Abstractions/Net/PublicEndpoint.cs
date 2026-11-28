using System.Net;
using System.Net.Sockets;

namespace LinqCode.Abstractions.Net;

/// <summary>
/// 出网地址策略：哪些主机名/地址不允许访问。
/// </summary>
/// <remarks>
/// 唯一实现放在契约层，是因为两个不相干的子系统都要用同一套判定：AI 端点校验（LinqCode.AI）
/// 与更新下载（LinqCode.Runtime）。LinqCode.AI 只依赖 Abstractions、LinqCode.Core 又不允许带项目引用，
/// 放在这里两边都能拿到，且不会出现「AI 挡了 169.254，更新器忘了挡」这种漏洞。
/// </remarks>
public static class PublicEndpoint
{
    /// <summary>本机名与云元数据名：即使解析结果没命中保留段也要先拒绝。</summary>
    public static bool IsBlockedHostName(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("metadata.google.internal", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("metadata", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>回环 + 私网/保留地址。严格出网场景用这个。</summary>
    public static bool IsBlockedAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return IPAddress.IsLoopback(address) || IsPrivateOrReserved(address);
    }

    /// <summary>
    /// 私网、链路本地、运营商保留、文档与组播地址（不含回环），
    /// 供需要放行回环但仍要挡住内网/保留段的调用方（如 MCP 端点校验）复用。
    /// </summary>
    public static bool IsPrivateOrReserved(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            return IsPrivateOrReserved(address.MapToIPv4());
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Any) ||
                address.IsIPv6LinkLocal ||
                address.IsIPv6SiteLocal ||
                address.IsIPv6Multicast)
            {
                return true;
            }

            var bytes = address.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC || IsDocumentationRange(address);
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return true;
        }

        var octets = address.GetAddressBytes();
        // 注意：回环（127/8）不在此列——它由 IsBlockedAddress 的 IPAddress.IsLoopback 单独拦截，
        // 而 MCP 等允许本地回环的调用方只复用本方法，因此这里必须放行回环。
        return octets[0] switch
        {
            0 or 10 => true,
            100 when octets[1] is >= 64 and <= 127 => true,
            169 when octets[1] == 254 => true,
            172 when octets[1] is >= 16 and <= 31 => true,
            192 when octets[1] == 0 && octets[2] is 0 or 2 => true,
            192 when octets[1] == 168 => true,
            198 when octets[1] is 18 or 19 => true,
            >= 224 => true,
            _ => false,
        };
    }

    private static bool IsDocumentationRange(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8;
    }
}
