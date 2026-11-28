using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
    /// <summary>
    /// 设置下一语句（DAP <c>gotoTargets</c> → <c>goto</c>）。
    /// <para>
    /// 【为什么先查能力再发请求】netcoredbg 对这两个请求回 <c>0x80004001</c>（E_NOTIMPL）。
    /// 直接发过去虽然也能拿到失败响应，但会把「适配器压根没这功能」伪装成一次运行时错误；
    /// 先看 initialize 的声明，就能在完全不动协议的情况下给出确定的「不支持」。
    /// </para>
    /// <para>
    /// 【为什么还要兜住调用失败】声明与实现可以不一致（声明了却回 E_NOTIMPL 的适配器真实存在），
    /// 所以两层都要：声明用来置灰菜单，异常折叠用来防止一次点击把暂停状态搞成红字错误。
    /// </para>
    /// <para>
    /// 【停在哪由适配器说】成功后不在这里伪造 <c>stopped</c>：DAP 的 goto 语义是
    /// 「恢复线程并停在目标位置」，适配器随后照常发 <c>stopped</c>（reason = goto），
    /// 两端的执行行高亮与调用栈刷新走的是同一条既有路径。
    /// </para>
    /// </summary>
    public async Task<DebugSetNextStatementResult> SetNextStatementAsync(
        int line,
        CancellationToken cancellationToken)
    {
        if (line < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(line), line, "行号从 1 开始。");
        }

        if (!Capabilities.SupportsSetNextStatement)
        {
            return DebugSetNextStatementResult.Unsupported(DebugMessages.SetNextStatementUnsupported);
        }

        DapClient client;
        try
        {
            client = RequireClient();
        }
        catch (InvalidOperationException)
        {
            return DebugSetNextStatementResult.Unsupported(DebugMessages.SetNextStatementUnsupported);
        }

        var thread = CurrentThreadId
            ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (thread is null)
        {
            return DebugSetNextStatementResult.Unsupported("当前没有可跳转的调试线程。");
        }

        try
        {
            var body = await client
                .SendRequestAsync(
                    "gotoTargets",
                    new JsonObject
                    {
                        ["source"] = new JsonObject { ["path"] = _sourcePath },
                        ["line"] = line,
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var targetId = SelectGotoTarget(DapJson.Array(body, "targets"), line);
            if (targetId is null)
            {
                return DebugSetNextStatementResult.Unsupported($"适配器没有为第 {line} 行返回可跳转的目标。");
            }

            await client
                .SendRequestAsync(
                    "goto",
                    new JsonObject { ["threadId"] = thread.Value, ["targetId"] = targetId.Value },
                    cancellationToken)
                .ConfigureAwait(false);

            return DebugSetNextStatementResult.Success;
        }
        catch (DebugSessionException ex)
        {
            // 适配器实现层面拒绝（E_NOTIMPL / 目标不可达）：照实转成可读原因，不升级成异常。
            return DebugSetNextStatementResult.Unsupported(ex.Message);
        }
    }

    /// <summary>
    /// 从 <c>gotoTargets</c> 的结果里挑一个目标。
    /// <para>
    /// 同一行可能有多个目标（例如 for 语句的初始化、条件、递增各是一个 IL 偏移）。
    /// 【为什么优先精确行】用户点的是「这一行」，跳进同一行的另一个偏移在语义上仍然正确，
    /// 但会让人看不出跳转发生过；所以先找行号完全一致的，找不到才退第一个。
    /// </para>
    /// </summary>
    private static int? SelectGotoTarget(JsonArray? targets, int line)
    {
        if (targets is null || targets.Count == 0)
        {
            return null;
        }

        foreach (var target in targets)
        {
            if (DapJson.Int(target, "id") is { } id && DapJson.Int(target, "line") == line)
            {
                return id;
            }
        }

        return DapJson.Int(targets[0], "id");
    }
}
