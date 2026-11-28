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

/// <summary>调试面板视图模型：会话状态、断点、调用栈、局部变量与输出都收敛在这里。</summary>
public sealed partial class DebuggerViewModel : ObservableObject, IDisposable
{
    private const int OutputLimit = 200_000;
    private readonly IDebugSessionFactory? _factory;
    private readonly ILocalizer _localizer;
    private readonly object _outputLock = new();
    private readonly StringBuilder _output = new();
    private bool _outputDirty;
    private bool _outputFlushArmed;

    private IDebugSession? _session;
    private QueryTabViewModel? _tab;
    private DebugFrameItem? _selectedFrame;
    private string _stateText;
    private string _outputText = string.Empty;
    private bool _isActive;
    private bool _isPaused;
    private bool _isAvailable;
    private bool _starting;
    private bool _isOutputVisible = true;
    private bool _isBreakpointsVisible = true;
    private bool _isCallStackVisible = true;
    private bool _isSourceVisible = true;
    private bool _isLocalsVisible = true;
    private int _frameVersion;
    private int _executionLine;
    private string _watchExpression = string.Empty;
    private bool _breakOnThrow;
    private bool _breakOnUnhandled;

    /// <summary>
    /// 当前适配器是否支持「设置下一语句」。取值只在会话启动后由
    /// <see cref="IDebugSession.Capabilities"/> 填充——那是适配器自己在 initialize 里声明的。
    /// </summary>
    private bool _supportsSetNextStatement;

    /// <summary>
    /// 监视表达式的有序清单。<see cref="Watches"/> 是它的投影——两者必须同步增删，
    /// 因为刷新时按清单重新求值，界面只读集合。
    /// </summary>
    private readonly List<string> _watchExpressions = [];

    /// <summary>监视刷新代次：切帧、继续运行时旧的求值结果必须作废，否则会覆盖新帧的值。</summary>
    private int _watchVersion;

    /// <summary>上一次停点的变量值（路径 → 值），用于标出运行中被改写的变量。</summary>
    private readonly Dictionary<string, string> _valueTracker = new(StringComparer.Ordinal);

    /// <summary>断点下发的串行队列：保证最后一次点击对应的集合是调试器里的最终状态。</summary>
    private Task _breakpointUpdate = Task.CompletedTask;

    public DebuggerViewModel(ILocalizer localizer, IDebugSessionFactory? factory)
    {
        _localizer = localizer;
        _factory = factory;
        _isAvailable = factory is not null;
        _stateText = localizer["Debug.State.Idle"];

        ContinueCommand = new AsyncRelayCommand(() => RunGuardedAsync(ContinueAsync), () => CanContinue);
        PauseCommand = new AsyncRelayCommand(() => RunGuardedAsync(PauseAsync), () => CanPause);
        StepOverCommand = new AsyncRelayCommand(() => RunGuardedAsync(StepOverAsync), () => CanStep);
        StepIntoCommand = new AsyncRelayCommand(() => RunGuardedAsync(StepIntoAsync), () => CanStep);
        StepOutCommand = new AsyncRelayCommand(() => RunGuardedAsync(StepOutAsync), () => CanStep);
        StopCommand = new AsyncRelayCommand(() => RunGuardedAsync(StopAsync), () => CanStop);
        RemoveBreakpointCommand = new RelayCommand<int>(RemoveBreakpoint);
        ClearOutputCommand = new RelayCommand(ClearOutput);
        AddWatchCommand = new AsyncRelayCommand(() => RunGuardedAsync(AddWatchAsync), () => CanAddWatch);
        RemoveWatchCommand = new RelayCommand<DebugWatchItem>(RemoveWatch);
    }
    public event EventHandler? StateChanged;

    public BulkObservableCollection<DebugBreakpointItem> Breakpoints { get; } = new();

    public BulkObservableCollection<DebugFrameItem> Frames { get; } = new();

    public BulkObservableCollection<DebugVariableNode> Locals { get; } = new();

    /// <summary>监视窗口的行：暂停时按当前帧求值，继续运行后值退回占位符。</summary>
    public BulkObservableCollection<DebugWatchItem> Watches { get; } = new();

    /// <summary>被调试查询的源码行，供面板内直接查看代码并高亮当前执行行。</summary>
    public BulkObservableCollection<DebugSourceLine> SourceLines { get; } = new();

    public ICommand ContinueCommand { get; }

    public ICommand PauseCommand { get; }

    public ICommand StepOverCommand { get; }

    public ICommand StepIntoCommand { get; }

    public ICommand StepOutCommand { get; }

    public ICommand StopCommand { get; }

    /// <summary>移除断点：只改编辑器断点集合，由 MainViewModel 统一同步到会话。</summary>
    public ICommand RemoveBreakpointCommand { get; }

    public ICommand ClearOutputCommand { get; }

    /// <summary>把输入框里的表达式加进监视清单（重复表达式不重复添加）。</summary>
    public ICommand AddWatchCommand { get; }

    /// <summary>删除一条监视；参数是 <see cref="DebugWatchItem"/> 本身。</summary>
    public ICommand RemoveWatchCommand { get; }

    /// <summary>
    /// 命令的统一兜底：会话异常退化成输出区一行，绝不让异步命令把异常抛进 UI 线程。
    /// </summary>
    private async Task RunGuardedAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (DebugSessionException ex)
        {
            AppendOutput(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            // 含 ObjectDisposedException：会话刚被停掉时的预期竞态。
            AppendOutput(ex.Message);
        }
    }
}
