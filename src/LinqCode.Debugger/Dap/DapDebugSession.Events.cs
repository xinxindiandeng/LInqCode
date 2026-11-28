using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
    private Task OnEventAsync(string name, JsonNode? body)
    {
        switch (name)
        {
            case "initialized":
                _initialized?.TrySetResult(true);
                break;
            case "stopped":
                return HandleStoppedAsync(body);
            case "breakpoint":
                HandleBreakpointEvent(body);
                break;
            case "continued":
                Interlocked.Increment(ref _stopVersion);
                SetCurrent(null, null);
                SetState(DebugState.Running);
                break;
            case "output":
                var text = DapJson.String(body, "output");
                if (!string.IsNullOrEmpty(text))
                {
                    Output?.Invoke(this, new DebugOutputEventArgs(DapJson.String(body, "category") ?? "console", text));
                }

                break;
            case "terminated":
            case "exited":
                RaiseTerminated();
                break;
        }

        return Task.CompletedTask;
    }

    private async Task HandleStoppedAsync(JsonNode? body)
    {
        Interlocked.Increment(ref _stopVersion);
        var threadId = DapJson.Int(body, "threadId");
        var reason = DapJson.String(body, "reason") ?? "breakpoint";
        var allThreadsStopped = DapJson.Bool(body, "allThreadsStopped");
        SetCurrent(threadId, null);

        if (threadId is { } thread)
        {
            try
            {
                var frames = await GetStackFramesAsync(thread, _cts.Token).ConfigureAwait(false);
                DebugStackFrame? frame = null;
                foreach (var candidate in frames)
                {
                    if (IsSourceFrame(candidate))
                    {
                        frame = candidate;
                        break;
                    }
                }

                frame ??= frames.Count > 0 ? frames[0] : null;
                if (frame is { Line: > 0 })
                {
                    SetCurrent(thread, frame.Line);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (DebugSessionException)
            {
            }
        }

        var description = await DescribeStopAsync(reason, body, threadId).ConfigureAwait(false);

        SetState(DebugState.Paused);
        Stopped?.Invoke(this, new DebugStoppedEventArgs(reason, threadId ?? 0, allThreadsStopped, description));

        // 这一次停下要么是启动时的入口断点，要么是「运行到光标」的临时断点：两者都已完成使命，
        // 立刻换成用户真实断点集合，避免循环里的同一行被反复命中。
        if (Interlocked.Exchange(ref _transientArmed, 0) == 1)
        {
            // 链式跟踪：Dispose 要等这次刷新结束，不能让后一次覆盖前一次的任务句柄。
            _transientRefresh = RunAfterAsync(_transientRefresh, RemoveTransientBreakpointAsync());
        }
    }

    private bool IsSourceFrame(DebugStackFrame frame)
    {
        if (string.IsNullOrEmpty(frame.FilePath))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(frame.FilePath),
                Path.GetFullPath(_sourcePath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private void SetCurrent(int? threadId, int? line)
    {
        lock (_gate)
        {
            _currentThreadId = threadId;
            _currentLine = line;
        }
    }

    private void SetState(DebugState state)
    {
        var previous = (DebugState)Interlocked.Exchange(ref _state, (int)state);
        if (previous != state)
        {
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(state));
        }
    }

    private void RaiseTerminated()
    {
        SetState(DebugState.Terminated);
        if (Interlocked.Exchange(ref _terminatedRaised, 1) == 0)
        {
            Terminated?.Invoke(this, EventArgs.Empty);
        }
    }
}
