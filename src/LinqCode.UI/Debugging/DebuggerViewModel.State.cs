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
    /// <summary>
    /// 「抛出异常时中断」（首次机会）。切换立刻生效：会话在跑就重新下发过滤器，
    /// 没启动则只记在本地，由下一次启动带进 <see cref="DebugLaunchOptions.ExceptionBreakpoints"/>。
    /// </summary>
    public bool BreakOnThrow
    {
        get => _breakOnThrow;
        set
        {
            if (SetProperty(ref _breakOnThrow, value))
            {
                _ = RunGuardedAsync(PushExceptionBreakpointsAsync);
            }
        }
    }

    /// <summary>「未经处理的异常时中断」。语义与生效时机同 <see cref="BreakOnThrow"/>。</summary>
    public bool BreakOnUnhandled
    {
        get => _breakOnUnhandled;
        set
        {
            if (SetProperty(ref _breakOnUnhandled, value))
            {
                _ = RunGuardedAsync(PushExceptionBreakpointsAsync);
            }
        }
    }

    /// <summary>当前勾选状态对应的过滤器集合，启动时覆盖到启动参数上。</summary>
    public DebugExceptionOptions ExceptionOptions => new(BreakOnThrow, BreakOnUnhandled);

    public bool IsAvailable
    {
        get => _isAvailable;
        private set => SetProperty(ref _isAvailable, value);
    }

    public bool IsActive
    {
        get => _isActive;
        private set
        {
            if (SetProperty(ref _isActive, value))
            {
                OnPropertyChanged(nameof(CanContinue));
                OnPropertyChanged(nameof(CanPause));
                OnPropertyChanged(nameof(CanStep));
                OnPropertyChanged(nameof(CanSetNextStatement));
                OnPropertyChanged(nameof(CanStop));
            }
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (SetProperty(ref _isPaused, value))
            {
                OnPropertyChanged(nameof(CanContinue));
                OnPropertyChanged(nameof(CanPause));
                OnPropertyChanged(nameof(CanStep));
                OnPropertyChanged(nameof(CanSetNextStatement));
                if (!value)
                {
                    // 离开暂停点（继续 / 步进 / 终止）后，监视里的值已经过期，退回占位符避免误读。
                    ClearWatchValues();
                }
            }
        }
    }

    public bool CanContinue => IsActive && IsPaused;

    public bool CanPause => IsActive && !IsPaused;

    public bool CanStep => IsActive && IsPaused;

    public bool CanStop => IsActive;

    /// <summary>
    /// 适配器是否声明了 DAP <c>supportsGotoTargetsRequest</c>。
    /// <para>未启动、或适配器没有声明时为 false——netcoredbg 就属于后者。</para>
    /// </summary>
    public bool SupportsSetNextStatement
    {
        get => _supportsSetNextStatement;
        private set
        {
            if (SetProperty(ref _supportsSetNextStatement, value))
            {
                OnPropertyChanged(nameof(CanSetNextStatement));
            }
        }
    }

    /// <summary>
    /// 「设置下一语句」是否可点：必须已暂停，且适配器真的实现了 gotoTargets。
    /// <para>
    /// 【为什么把能力也算进去】否则菜单项永远是亮的，点下去只会在输出区留一行
    /// 「Failed command 'gotoTargets' : 0x80004001」；用户会以为是调试器坏了。
    /// </para>
    /// </summary>
    public bool CanSetNextStatement => IsActive && IsPaused && SupportsSetNextStatement;

    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    /// <summary>
    /// 把当前开关状态推给在跑的会话。会话不存在时静默返回——此时勾选只影响下一次启动。
    /// </summary>
    private async Task PushExceptionBreakpointsAsync()
    {
        if (_session is { } session)
        {
            await session.SetExceptionBreakpointsAsync(ExceptionOptions, CancellationToken.None)
                .ConfigureAwait(true);
        }
    }

    private void ResetTabState(QueryTabViewModel? tab)
    {
        // 会话结束即清空断点列表：面板里的断点是“当前会话的验证结果”，
        // 会话结束后继续展示会让人以为查询上还有断点。
        Breakpoints.ClearAll();
        // 能力跟着会话走：会话没了，「设置下一语句」也就不该还亮着。
        SupportsSetNextStatement = false;
        if (tab is not null)
        {
            tab.ExecutionLine = 0;
            tab.IsDebugging = false;
            tab.VerifiedBreakpoints.ClearAll();
        }
    }

    private void UpdateState(DebugState state)
    {
        IsActive = state is not (DebugState.Idle or DebugState.Terminated);
        IsPaused = state == DebugState.Paused;
        if (state == DebugState.Running)
        {
            // 恢复运行后旧停点的调用栈/变量已失效，先清空，下一次 stopped 再刷新。
            ClearPausedState();
        }

        StateText = _localizer["Debug.State." + state];
        (ContinueCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (PauseCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (StepOverCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (StepIntoCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (StepOutCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (StopCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClearPausedState()
    {
        _frameVersion++;
        Frames.ClearAll();
        Locals.ClearAll();
        SelectedFrame = null;
    }
}
