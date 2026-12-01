using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Localization;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Debugging;

public sealed partial class DebuggerViewModel
{
    /// <summary>当前暂停行（1 基，0 表示未暂停）：同时驱动面板源码高亮与编辑器执行行标记。</summary>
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

            OnPropertyChanged(nameof(ExecutionLine));
            if (_tab is { } tab)
            {
                tab.ExecutionLine = value;
            }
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

    /// <summary>运行到光标：会话层用临时断点实现，这里只负责清掉当前执行行标记。</summary>
    public async Task RunToLineAsync(int line)
    {
        if (_session is { } session && CanContinue && line > 0)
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
        if (_session is { } session && CanContinue && line > 0)
        {
            RestoreBreakpointsAfterStop = true;
            _tab?.DisableAllBreakpoints();
            ExecutionLine = 0;
            await session.RunToLineAsync(line, CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 设置下一语句：把指令指针移到指定行，不执行中间代码。
    /// <para>
    /// 【失败只写输出区】适配器不支持是常态（netcoredbg 恒不支持），这不是会话故障，
    /// 不能抛异常让 <c>RunGuardedAsync</c> 当错误处理；把原因写进适配器输出即可。
    /// </para>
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

    private async Task StepAsync(Func<IDebugSession, Task> step)
    {
        if (_session is { } session && CanStep)
        {
            ExecutionLine = 0;

            await step(session).ConfigureAwait(true);
        }
    }
}
