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
    // 失败归一：异常与状态码翻译成人话，并区分「传输失败可重试」与「语义失败」。
    /// <summary>把底层异常翻译成一句能看懂的中文，避免把 <c>Response status code</c> 之类的英文原样丢给用户。</summary>
    private static string Describe(Exception exception) => exception switch
    {
        UpdateException => exception.Message,
        HttpRequestException => "网络连接失败，请检查网络或代理设置（HTTPS_PROXY）。",
        TaskCanceledException => "连接超时，请稍后重试。",
        SocketException => "无法解析更新服务器地址，请检查网络或 DNS 设置。",
        JsonException => "更新清单不是有效的 JSON。",
        _ => exception.Message,
    };

    /// <summary>HTTP 非 2xx 的中文说明；<paramref name="what"/> 用来区分清单与安装包。</summary>
    private static string DescribeStatus(HttpStatusCode status, string what) => (int)status switch
    {
        404 => $"服务器返回 404：找不到{what}（可能尚未发布正式版本，或仓库名/通道配置不正确）。",
        401 => $"服务器返回 401：没有权限访问{what}。",
        403 => $"服务器返回 403：访问被拒绝（可能是代理或防火墙拦截，或 GitHub 触发限流）。",
        >= 500 => $"服务器返回 {(int)status}：更新服务器暂时不可用，请稍后重试。",
        _ => $"服务器返回 {(int)status}：无法获取{what}。",
    };

    private static bool IsTransportFailure(Exception exception) =>
        exception is UpdateException or HttpRequestException or TaskCanceledException or SocketException or JsonException;
}
