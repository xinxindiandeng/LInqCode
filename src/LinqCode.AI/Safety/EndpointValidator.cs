using System.Net;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Net;

namespace LinqCode.AI.Safety;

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
            addresses = await _resolve(uri.DnsSafeHost, cancellationToken).ConfigureAwait(false);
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
        return await ValidateAsync(target.AbsoluteUri, cancellationToken).ConfigureAwait(false);
    }

    // 地址策略与更新下载共用唯一实现（LinqCode.Abstractions.Net.PublicEndpoint），
    // 避免出现「AI 挡住了 169.254 而更新器忘了挡」这类两套判定漂移。
    public static bool IsBlockedHostName(string host) => PublicEndpoint.IsBlockedHostName(host);

    public static bool IsBlockedAddress(IPAddress address) => PublicEndpoint.IsBlockedAddress(address);

    /// <summary>
    /// 私网、链路本地、运营商保留、文档与组播地址（不含回环）。
    /// 供需要放行回环但仍要挡住内网/保留段的调用方（如 MCP 端点校验）复用。
    /// </summary>
    public static bool IsPrivateOrReserved(IPAddress address) => PublicEndpoint.IsPrivateOrReserved(address);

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