using System.Net;
using System.Net.Sockets;
using Lp.Abstractions.Ai;

namespace Lp.AI.Safety;

/// <summary>拒绝非公网端点，并在 DNS 与重定向后重复校验，避免 SSRF。</summary>
public sealed class EndpointValidator
{
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;

    public EndpointValidator()
        : this((host, cancellationToken) => Dns.GetHostAddressesAsync(host, cancellationToken))
    {
    }

    public EndpointValidator(Func<string, CancellationToken, Task<IPAddress[]>> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        _resolve = resolve;
    }

    public async Task<Uri> ValidateAsync(string endpoint, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw Rejected("只允许不含用户信息的 http/https 地址");
        }

        if (IsBlockedHostName(uri.Host))
        {
            throw Rejected("不允许访问本机或元数据地址");
        }

        IPAddress[] addresses;
        try
        {
            addresses = await _resolve(uri.DnsSafeHost, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new AiException(AiErrorCodes.EndpointRejected, "AI 端点域名解析失败", exception);
        }

        if (addresses.Length == 0 || addresses.Any(IsBlockedAddress))
        {
            throw Rejected("AI 端点解析到非公网地址");
        }

        return uri;
    }

    public async Task<Uri> ValidateRedirectAsync(Uri target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return await ValidateAsync(target.AbsoluteUri, cancellationToken);
    }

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

    public static bool IsBlockedAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        // 回环 + 私网/保留地址一律拒绝。回环单独判，供 MCP 等允许本地回环的调用方复用 IsPrivateOrReserved。
        return IPAddress.IsLoopback(address) || IsPrivateOrReserved(address);
    }

    /// <summary>
    /// 私网、链路本地、运营商保留、文档与组播地址（不含回环）。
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

    private static AiException Rejected(string message) =>
        new(AiErrorCodes.EndpointRejected, message);
}

public sealed class AiException : Exception
{
    public AiException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public AiException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }

    /// <summary>429/5xx/408 可退避重试；认证、端点和协议错误不重试。</summary>
    public bool IsRetryable { get; init; }
}