namespace LinqCode.UI.Shell;

// 运行/调试的运行态：IsRunning / IsDebugging / HasDebugSession 三个开关都汇到 RaiseResultsState，
// ExecutionLine(暂停行) 与 NavigationLine(导航行) 语义不同，别混用。
public sealed partial class QueryTabViewModel
{
    /// <summary>本次调试是否真正启动过会话；用于区分“启动失败”和“运行后结束”。</summary>
    public bool DebugSessionRan
    {
        get => _debugSessionRan;
        set => SetProperty(ref _debugSessionRan, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (SetProperty(ref _isRunning, value))
            {
                RaiseResultsState();
            }
        }
    }

    public bool IsDebugging
    {
        get => _isDebugging;
        set
        {
            if (SetProperty(ref _isDebugging, value))
            {
                RaiseResultsState();
            }
        }
    }

    /// <summary>调试会话结束后保留结果区，让用户还能看到调试输出与最终状态。</summary>
    public bool HasDebugSession
    {
        get => _hasDebugSession;
        set
        {
            if (SetProperty(ref _hasDebugSession, value))
            {
                RaiseResultsState();
            }
        }
    }

    public int ExecutionLine
    {
        get => _executionLine;
        set
        {
            if (SetProperty(ref _executionLine, value))
            {
                OnPropertyChanged(nameof(HasExecutionPoint));
            }
        }
    }

    /// <summary>当前是否有暂停行（调试菜单「跳到执行点」据此置灰）。</summary>
    public bool HasExecutionPoint => ExecutionLine > 0;

    /// <summary>编辑器导航目标行（双击调用栈帧时写入），仅用于滚动/定位光标，不表示暂停位置。</summary>
    public int NavigationLine
    {
        get => _navigationLine;
        set => SetProperty(ref _navigationLine, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public long ElapsedMs
    {
        get => _elapsedMs;
        set => SetProperty(ref _elapsedMs, value);
    }
}
