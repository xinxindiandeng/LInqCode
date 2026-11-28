using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
    /// <summary>
    /// 运行期切换异常中断开关。适配器收到后立即重算异常断点集合，无需重启会话。
    /// </summary>
    public async Task SetExceptionBreakpointsAsync(
        DebugExceptionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        await SendExceptionBreakpointsAsync(options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 下发异常断点过滤器。
    /// <para>
    /// 【为什么是 all / user-unhandled 这两个 id】netcoredbg 在 <c>initialize</c> 里只声明这两个
    /// 过滤器（源码 <c>g_VSCodeFilters</c>：<c>all</c>→THROW、<c>user-unhandled</c>→USER_UNHANDLED），
    /// 传别的名字不会报错，但也不会停——等于用户点了开关却没反应。
    /// </para>
    /// <para>两个都关时下发空数组：这是适配器的默认状态，也是本功能支持之前的行为。</para>
    /// </summary>
    private async Task SendExceptionBreakpointsAsync(
        DebugExceptionOptions options,
        CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var filters = new JsonArray();
        if (options.BreakOnThrow)
        {
            filters.Add("all");
        }

        if (options.BreakOnUnhandled)
        {
            filters.Add("user-unhandled");
        }

        await client.SendRequestAsync(
                "setExceptionBreakpoints",
                new JsonObject { ["filters"] = filters },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 组装「为什么停下」的说明文字。
    /// <para>
    /// 【为什么异常要额外问一次】netcoredbg 的 <c>stopped.text</c> 只给
    /// <c>Exception thrown: 'System.DivideByZeroException' in LpQuery_xxx.exe</c>——
    /// 有类型、没有消息，还带一个用户看不懂的临时程序集名。真正的
    /// <c>exceptionId</c> / <c>description</c> 只能通过 <c>exceptionInfo</c> 取。
    /// </para>
    /// <para>
    /// 【为什么吞掉失败】会话可能已在终止途中，或异常已被适配器丢弃，这时 exceptionInfo 会回
    /// 0x80004005。拿不到就退回 <c>text</c>，再没有就是 null——少一句说明，
    /// 不能让一次正常的暂停变成错误弹窗。
    /// </para>
    /// </summary>
    private async Task<string?> DescribeStopAsync(string reason, JsonNode? body, int? threadId)
    {
        var rawText = DapJson.String(body, "text");
        var text = string.IsNullOrWhiteSpace(rawText) ? null : rawText;

        if (!string.Equals(reason, DebugStopReasons.Exception, StringComparison.Ordinal)
            || threadId is not { } thread)
        {
            return text;
        }

        return await TryDescribeExceptionAsync(thread).ConfigureAwait(false) ?? text;
    }

    /// <summary>问适配器要当前线程上那个异常的类型与消息；拿不到返回 null。</summary>
    private async Task<string?> TryDescribeExceptionAsync(int threadId)
    {
        try
        {
            var info = await RequireClient()
                .SendRequestAsync(
                    "exceptionInfo",
                    new JsonObject { ["threadId"] = threadId },
                    _cts.Token)
                .ConfigureAwait(false);

            var id = DapJson.String(info, "exceptionId");
            var description = DapJson.String(info, "description");
            return DapExceptionText.Compose(id, description);
        }
        catch (DebugSessionException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // 会话正在释放：客户端已被置空，当前这一停已经没人关心了。
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }
}
