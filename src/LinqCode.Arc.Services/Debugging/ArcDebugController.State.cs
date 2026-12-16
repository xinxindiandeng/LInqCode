using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

public sealed partial class ArcDebugController
{
    /// <summary>组合根有没有注入调试会话工厂；没有时面板显示可操作原因。</summary>
    public bool IsAvailable => _factory is not null;

    public bool IsActive
    {
        get => _isActive;
        private set
        {
            if (SetProperty(ref _isActive, value))
            {
                RaiseCommandStates();
                // 菜单项用 IsEnabled 绑定（行号要在界面层取，做不成命令），必须单独通知。
                RaisePropertyChanged(nameof(CanSetNextStatement));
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
                RaiseCommandStates();
                RaisePropertyChanged(nameof(CanSetNextStatement));
                if (!value)
                {
                    // 离开暂停点（继续 / 步进 / 终止）后监视里的值已过期，退回占位符避免误读。
                    ClearWatchValues();
                }
            }
        }
    }

    public bool CanContinue => IsActive && IsPaused;

    public bool CanPause => IsActive && !IsPaused;

    public bool CanStep => IsActive && IsPaused;

    /// <summary>运行到光标只在已暂停时有意义；未启动的路径由文档层直接走「启动并跑到该行」。</summary>
    public bool CanRunToLine => IsActive && IsPaused;

    /// <summary>
    /// 适配器是否声明了 DAP <c>supportsGotoTargetsRequest</c>。netcoredbg 不声明，故恒为 false。
    /// </summary>
    public bool SupportsSetNextStatement
    {
        get => _supportsSetNextStatement;
        private set
        {
            if (SetProperty(ref _supportsSetNextStatement, value))
            {
                RaisePropertyChanged(nameof(CanSetNextStatement));
                RaiseCommandStates();
            }
        }
    }

    /// <summary>
    /// 「设置下一语句」是否可点：已暂停 + 适配器真的实现了 gotoTargets。
    /// <para>
    /// 【为什么不是「永远可点、点了再说」】那样菜单看着能用，点下去只在输出区留一行
    /// <c>Failed command 'gotoTargets' : 0x80004001</c>，等于把适配器的实现缺口推给用户猜。
    /// </para>
    /// </summary>
    public bool CanSetNextStatement => IsActive && IsPaused && SupportsSetNextStatement;

    public bool CanStop => IsActive;

    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    private void OnStateChanged(object? sender, DebugStateChangedEventArgs e) => _post(() => UpdateState(e.State));

    private void ResetDocumentState(ArcDocument? document)
    {
        // 会话结束即清空面板断点列表：它展示的是「当前会话的验证结果」。
        Breakpoints.ClearAll();
        // 能力跟着会话走：会话没了，「设置下一语句」就不该还亮着。
        SupportsSetNextStatement = false;
        if (document is null)
        {
            return;
        }

        document.ExecutionLine = 0;
        document.IsDebugging = false;
        document.VerifiedBreakpoints.ClearAll();
    }

    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    private void UpdateState(DebugState state)
    {
        IsActive = state is not (DebugState.Idle or DebugState.Terminated);
        IsPaused = state == DebugState.Paused;
        if (state == DebugState.Running)
        {
            // 恢复运行后旧停点的调用栈/变量已失效，下一次 stopped 再刷新。
            ClearPausedState();
        }

        StateText = state switch
        {
            DebugState.Starting => Loc("Debug.State.Starting", "启动中…"),
            DebugState.Running => Loc("Debug.State.Running", "运行中…"),
            DebugState.Paused => Loc("Debug.State.Paused", "已暂停"),
            DebugState.Terminated => Loc("Debug.State.Terminated", "已停止"),
            _ => Loc("Debug.State.Idle", "空闲"),
        };
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        ContinueCommand.RaiseCanExecuteChanged();
        PauseCommand.RaiseCanExecuteChanged();
        StepOverCommand.RaiseCanExecuteChanged();
        StepIntoCommand.RaiseCanExecuteChanged();
        StepOutCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
    }

    private void ClearPausedState()
    {
        _frameVersion++;
        Frames.ClearAll();
        Locals.ClearAll();
        SelectedFrame = null;
    }
}
