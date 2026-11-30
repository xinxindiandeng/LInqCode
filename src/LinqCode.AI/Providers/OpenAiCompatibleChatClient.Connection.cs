using System.Net;
using System.Net.Sockets;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;

namespace LinqCode.AI.Providers;

// 建连护栏：ConnectCallback 只用「本回调刚校验通过的地址」，消灭校验与连接之间的二次 DNS 解析。
public sealed partial class OpenAiCompatibleChatClient
{

    /// <summary>
    /// 连接时复检：校验阶段解析一次 DNS，真正连接时 HttpClient 会再解析一次——
    /// 短 TTL 域名可在两次解析间切到私网地址（DNS rebinding 绕过 SSRF 校验）。
    /// <see cref="SocketsHttpHandler.ConnectCallback"/> 让连接只用「本回调刚校验过的地址」，
    /// 消灭第二次解析。
    /// </summary>
    private static SocketsHttpHandler CreateGuardedHandler()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            // 连接超时兜底：调用方 token 覆盖不到的半开连接不会永久挂起。
            ConnectTimeout = TimeSpan.FromSeconds(30),
        };
        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            var host = context.DnsEndPoint.Host;
            var addresses = IPAddress.TryParse(host, out var literal)
                ? [literal]
                : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0 || addresses.Any(EndpointValidator.IsBlockedAddress))
            {
                throw new AiException(
                    AiErrorCodes.EndpointRejected,
                    "AI 端点在连接时解析到非公网地址（可能的 DNS rebinding）");
            }

            Exception? lastError = null;
            foreach (var address in addresses)
            {
                if (EndpointValidator.IsBlockedAddress(address))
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
                    // 该地址连不通就试下一个（v4/v6 双栈场景）；取消则直接传播。
                    socket.Dispose();
                    lastError = ex;
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }

            throw lastError ?? new AiException(AiErrorCodes.EndpointRejected, "AI 端点没有可用地址");
        };
        return handler;
    }
}