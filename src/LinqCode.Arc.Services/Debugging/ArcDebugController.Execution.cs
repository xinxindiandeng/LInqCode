using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

public sealed partial class ArcDebugController
{
    /// <summary>当前暂停行（1 基，0 表示未暂停）；同时驱动编辑器执行行标记。</summary>
    public int ExecutionLine
    {
        get => _executionLine;
        private set
        {
            if (_executionLine == value)
            {
                return;
            }

            if (_executionLine > 0 && _executionLine <= SourceLines.Count)
            {
                SourceLines[_executionLine - 1].IsCurrent = false;
            }

            _executionLine = value;
            if (value > 0 && value <= SourceLines.Count)
            {
                SourceLines[value - 1].IsCurrent = true;
            }

            RaisePropertyChanged(nameof(ExecutionLine));
            if (_document is { } document)
            {
                document.ExecutionLine = value;
            }
        }
    }

    public bool IsDebugging(ArcDocument document) => IsActive && document is not null && ReferenceEquals(_document, document);

    /// <summary>双击调用栈帧：把编辑器定位到该帧所在行。</summary>
    public void ActivateFrame(ArcDebugFrame? frame)
    {
        if (frame is { Line: > 0 } && _document is { } document)
        {
            document.RequestNavigation(frame.Line);
        }
    }

    /// <summary>双击断点列表项：把编辑器定位到断点行。</summary>
    public void ActivateBreakpoint(ArcBreakpointItem? breakpoint)
    {
        if (breakpoint is not null && _document is { } document)
        {
            document.RequestNavigation(breakpoint.Line);
        }
    }

    public async Task ContinueAsync()
    {
        if (_session is { } session && CanContinue)
        {
            ExecutionLine = 0;
            await session.ContinueAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    public async Task PauseAsync()
    {
        if (_session is { } session && CanPause)
        {
            await session.PauseAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    public Task StepOverAsync() => StepAsync(session => session.StepOverAsync(CancellationToken.None));

    public Task StepIntoAsync() => StepAsync(session => session.StepIntoAsync(CancellationToken.None));

    public Task StepOutAsync() => StepAsync(session => session.StepOutAsync(CancellationToken.None));

    private async Task StepAsync(Func<IDebugSession, Task> step)
    {
        if (_session is { } session && CanStep)
        {
            ExecutionLine = 0;
            await step(session).ConfigureAwait(true);
        }
    }

    /// <summary>运行到光标：会话层用临时断点实现，这里只清掉当前执行行标记。</summary>
    public async Task RunToLineAsync(int line)
    {
        if (_session is { } session && CanRunToLine && line > 0)
        {
            ExecutionLine = 0;
            await session.RunToLineAsync(line, CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 运行到光标并忽略现有断点：先把用户断点挂起，停下后由 <see cref="RestoreSuspendedBreakpoints"/> 恢复。
    /// </summary>
    public async Task RunToLineIgnoringBreakpointsAsync(int line)
    {
        if (_session is { } session && CanRunToLine && line > 0)
        {
            RestoreBreakpointsAfterStop = true;
            _document?.DisableAllBreakpoints();
            ExecutionLine = 0;
            await session.RunToLineAsync(line, CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 设置下一语句：把指令指针移到指定行，不执行中间代码（与 WPF 版同一语义）。
    /// <para>适配器不支持时把原因写进调试输出，不抛异常——那是常态，不是会话故障。</para>
    /// </summary>
    public async Task SetNextStatementAsync(int line)
    {
        if (_session is not { } session || !CanSetNextStatement || line < 1)
        {
            return;
        }

        var result = await session.SetNextStatementAsync(line, CancellationToken.None).ConfigureAwait(true);
        if (!result.Moved && !string.IsNullOrEmpty(result.Reason))
        {
            AppendOutput(result.Reason);
        }
    }

    private void LoadSource(ArcDocument document)
    {
        // 攒好整份源码行再一次性换上：逐条 Add 会在 Reset 之后继续发通知，
        // 绑定 SourceLines 的列表在重建容器期间撞上就是「集合已修改」。
        var lines = document.Code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var rows = new List<ArcSourceLine>(lines.Length);
        for (var index = 0; index < lines.Length; index++)
        {
            rows.Add(new ArcSourceLine(index + 1, lines[index]));
        }

        SourceLines.ReplaceAll(rows);
    }
}
