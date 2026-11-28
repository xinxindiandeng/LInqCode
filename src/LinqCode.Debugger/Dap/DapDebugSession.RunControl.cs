using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
    public async Task RunToLineAsync(int line, CancellationToken cancellationToken)
    {
        if (line < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(line), line, "行号从 1 开始。");
        }

        var client = RequireClient();

        // 用户在这行本来就有断点：continue 命中的就是用户断点，不需要也不该再加临时断点
        // （加了以后撤销时会把用户断点一起抹掉）。
        if (_userBreakpoints.Any(breakpoint => breakpoint.Line == line))
        {
            await ResumeAsync("continue", cancellationToken).ConfigureAwait(false);
            return;
        }

        var thread = CurrentThreadId
            ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (thread is null)
        {
            throw new DebugSessionException("当前没有可恢复的调试线程。") { Code = DebugErrorCodes.NotStarted };
        }

        _transientLine = line;
        Interlocked.Exchange(ref _transientArmed, 1);

        // 上一次临时断点的撤销是 fire-and-forget：这里必须排在它后面，
        // 否则两次 setBreakpoints 会互相覆盖，最终适配器里留下的是哪一份全看调度。
        var set = SendBreakpointsAsync(
            _userBreakpoints.Append(new BreakpointSpec(line)).ToArray(),
            _userBreakpoints.Count,
            cancellationToken);
        _transientRefresh = RunAfterAsync(_transientRefresh, set);
        await _transientRefresh.ConfigureAwait(false);

        await ResumeAsync("continue", cancellationToken).ConfigureAwait(false);
    }

    public Task ContinueAsync(CancellationToken cancellationToken) => ResumeAsync("continue", cancellationToken);

    public Task StepOverAsync(CancellationToken cancellationToken) => ResumeAsync("next", cancellationToken);

    public Task StepIntoAsync(CancellationToken cancellationToken) => ResumeAsync("stepIn", cancellationToken);

    public Task StepOutAsync(CancellationToken cancellationToken) => ResumeAsync("stepOut", cancellationToken);

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var threadId = CurrentThreadId ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (threadId is null)
        {
            return;
        }

        await client.SendRequestAsync(
                "pause",
                new JsonObject { ["threadId"] = threadId.Value },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ResumeAsync(string command, CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var thread = CurrentThreadId
            ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (thread is null)
        {
            throw new DebugSessionException("当前没有可恢复的调试线程。") { Code = DebugErrorCodes.NotStarted };
        }

        var version = Volatile.Read(ref _stopVersion);
        await client.SendRequestAsync(
                command,
                new JsonObject { ["threadId"] = thread.Value },
                cancellationToken)
            .ConfigureAwait(false);

        // 适配器可能尚未发送 stopped/continued；只有期间没有新的停止事件才切回运行态。
        if (Volatile.Read(ref _stopVersion) == version)
        {
            SetCurrent(null, null);
            SetState(DebugState.Running);
        }
    }

    private async Task<int?> GetFirstThreadAsync(DapClient client, CancellationToken cancellationToken)
    {
        var body = await client.SendRequestAsync("threads", null, cancellationToken).ConfigureAwait(false);
        return DapJson.Array(body, "threads")?
            .Select(item => DapJson.Int(item, "id"))
            .FirstOrDefault(id => id is not null);
    }
}
