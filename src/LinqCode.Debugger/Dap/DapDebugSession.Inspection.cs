using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
    public async Task<IReadOnlyList<DebugStackFrame>> GetStackFramesAsync(
        int? threadId,
        CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var thread = threadId ?? CurrentThreadId ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (thread is null)
        {
            return Array.Empty<DebugStackFrame>();
        }

        var body = await client.SendRequestAsync(
                "stackTrace",
                new JsonObject
                {
                    ["threadId"] = thread.Value,
                    ["startFrame"] = 0,
                    ["levels"] = 50,
                },
                cancellationToken)
            .ConfigureAwait(false);

        var frames = new List<DebugStackFrame>();
        if (DapJson.Array(body, "stackFrames") is not { } array)
        {
            return frames;
        }

        foreach (var item in array)
        {
            if (DapJson.Int(item, "id") is not { } id)
            {
                continue;
            }

            var source = item?["source"];
            frames.Add(new DebugStackFrame(
                id,
                DapJson.String(item, "name") ?? "?",
                DapJson.String(source, "path"),
                DapJson.Int(item, "line") ?? 0,
                DapJson.Int(item, "column") ?? 0));
        }

        return frames;
    }

    public async Task<IReadOnlyList<DebugScope>> GetScopesAsync(int frameId, CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var body = await client.SendRequestAsync(
                "scopes",
                new JsonObject { ["frameId"] = frameId },
                cancellationToken)
            .ConfigureAwait(false);

        var scopes = new List<DebugScope>();
        if (DapJson.Array(body, "scopes") is not { } array)
        {
            return scopes;
        }

        foreach (var item in array)
        {
            if (DapJson.Int(item, "variablesReference") is not { } reference)
            {
                continue;
            }

            scopes.Add(new DebugScope(
                reference,
                DapJson.String(item, "name") ?? "Scope",
                DapJson.Bool(item, "expensive")));
        }

        return scopes;
    }

    public async Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(
        int variablesReference,
        CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var body = await client.SendRequestAsync(
                "variables",
                new JsonObject { ["variablesReference"] = variablesReference },
                cancellationToken)
            .ConfigureAwait(false);

        var variables = new List<DebugVariable>();
        if (DapJson.Array(body, "variables") is not { } array)
        {
            return variables;
        }

        foreach (var item in array)
        {
            var name = DapJson.String(item, "name");
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            variables.Add(new DebugVariable(
                name,
                DapJson.String(item, "value") ?? string.Empty,
                DapJson.String(item, "type"),
                DapJson.Int(item, "variablesReference") ?? 0));
        }

        return variables;
    }

    /// <summary>
    /// 求值一个表达式（监视窗口）。用 DAP 的 <c>evaluate</c>，<c>context</c> 固定 "watch"：
    /// netcoredbg 按 context 决定求值语义（watch 允许访问当前帧的局部变量，repl 则更像命令行）。
    /// <para>
    /// 失败（表达式非法 / 变量不在作用域 / 帧已失效）折叠成 <see cref="DebugEvaluation.IsError"/>，
    /// 不让异常穿到界面层——否则一次手滑输入就会把暂停状态打成错误弹窗。
    /// </para>
    /// </summary>
    public async Task<DebugEvaluation> EvaluateAsync(
        string expression,
        int? frameId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        // 会话未启动属于调用方错误（不是用户输入问题），这里照常抛 DBG.NOT_STARTED。
        var client = RequireClient();

        var arguments = new JsonObject
        {
            ["expression"] = expression,
            ["context"] = "watch",
        };
        if (frameId is > 0)
        {
            arguments["frameId"] = frameId.Value;
        }

        try
        {
            var body = await client.SendRequestAsync("evaluate", arguments, cancellationToken)
                .ConfigureAwait(false);

            return new DebugEvaluation(
                expression,
                DapJson.String(body, "result") ?? string.Empty,
                DapJson.String(body, "type"),
                IsError: false,
                DapJson.Int(body, "variablesReference") ?? 0);
        }
        catch (DebugSessionException ex)
        {
            return new DebugEvaluation(expression, ex.Message, null, IsError: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 用户主动取消（例如连续敲回车、切帧），按“未求值”返回而不是报错。
            return new DebugEvaluation(expression, "求值已取消", null, IsError: true);
        }
    }
}
