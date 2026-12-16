using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

/// <summary>
/// 调试面板的模型：会话状态、断点、调用栈、局部变量与适配器输出都收敛在这里。
/// </summary>
/// <remarks>
/// 与 WPF 版 <c>DebuggerViewModel</c> 是同一套语义，去掉了 WPF 的 Dispatcher 依赖：
/// 跨线程回写统一走组合根注入的 <c>post</c>，离屏验收里同步执行。
/// 它只驱动「当前这一个文档」的会话——断点属于文档，会话结束就清空验证结果。
/// </remarks>
public sealed partial class ArcDebugController : ObservableObject, IDisposable
{
    private const int OutputLimit = 200_000;

    /// <summary>
    /// 输出行的展示上限。列表是「跟随最新输出」的视图，不是全文查看器：
    /// 超过上限丢最前面的行，保住刷新时的拆行成本（字符总量另有 <see cref="OutputLimit"/> 兜底）。
    /// </summary>
    internal const int OutputLineLimit = 1000;

    private readonly IDebugSessionFactory? _factory;
    private readonly Action<Action> _post;
    private readonly object _outputLock = new();
    private readonly StringBuilder _output = new();
    private bool _outputDirty;
    private bool _outputFlushArmed;
    private readonly Dictionary<string, string> _valueTracker = new(StringComparer.Ordinal);

    private IDebugSession? _session;
    private ArcDocument? _document;
    private ArcDebugFrame? _selectedFrame;
    private string _stateText = ArcLocalizationHub.Current?["Debug.State.Idle"] ?? "空闲";
    private string _outputText = string.Empty;
    private bool _isActive;
    private bool _isPaused;
    private bool _starting;
    private int _frameVersion;
    private int _executionLine;
    private string _watchExpression = string.Empty;
    private bool _breakOnThrow;
    private bool _breakOnUnhandled;

    /// <summary>
    /// 适配器是否实现 DAP <c>gotoTargets</c>（「设置下一语句」的前提）。
    /// 只在会话启动后由 <see cref="IDebugSession.Capabilities"/> 填充，握手前恒为 false。
    /// </summary>
    private bool _supportsSetNextStatement;

    /// <summary>
    /// 监视表达式清单（有序）。<see cref="Watches"/> 是它的投影：刷新按清单重算，界面只读集合。
    /// </summary>
    private readonly List<string> _watchExpressions = [];

    /// <summary>监视刷新代次：切帧或离开暂停点时，在途的求值结果必须作废。</summary>
    private int _watchVersion;

    /// <summary>断点下发的串行队列：保证最后一次点击对应的集合是调试器里的最终状态。</summary>
    private Task _breakpointUpdate = Task.CompletedTask;

    public ArcDebugController(IDebugSessionFactory? factory, Action<Action>? post = null)
    {
        _factory = factory;
        _post = post ?? (action => action());

        ContinueCommand = new RelayCommand(ContinueAsync, () => CanContinue);
        PauseCommand = new RelayCommand(PauseAsync, () => CanPause);
        StepOverCommand = new RelayCommand(StepOverAsync, () => CanStep);
        StepIntoCommand = new RelayCommand(StepIntoAsync, () => CanStep);
        StepOutCommand = new RelayCommand(StepOutAsync, () => CanStep);
        StopCommand = new RelayCommand(StopAsync, () => CanStop);
        RemoveBreakpointCommand = new RelayCommand<int>(RemoveBreakpoint);
        ClearOutputCommand = new RelayCommand(ClearOutput);
        AddWatchCommand = new RelayCommand(() => _ = AddWatchAsync(), () => CanAddWatch);
        RemoveWatchCommand = new RelayCommand<ArcDebugWatchItem>(RemoveWatch);
    }

    /// <summary>当前会话的断点（含验证结果）。集合实例不变，内容整体替换。</summary>
    public BulkObservableCollection<ArcBreakpointItem> Breakpoints { get; } = new();

    public BulkObservableCollection<ArcDebugFrame> Frames { get; } = new();

    public BulkObservableCollection<ArcDebugVariableNode> Locals { get; } = new();

    /// <summary>监视窗口的行：暂停时按当前帧求值，离开暂停点后退回占位符。</summary>
    public BulkObservableCollection<ArcDebugWatchItem> Watches { get; } = new();

    /// <summary>被调试查询的源码行，供面板内查看代码并高亮当前执行行。</summary>
    public BulkObservableCollection<ArcSourceLine> SourceLines { get; } = new();

    public RelayCommand ContinueCommand { get; }

    public RelayCommand PauseCommand { get; }

    public RelayCommand StepOverCommand { get; }

    public RelayCommand StepIntoCommand { get; }

    public RelayCommand StepOutCommand { get; }

    public RelayCommand StopCommand { get; }

    public RelayCommand<int> RemoveBreakpointCommand { get; }

    public RelayCommand ClearOutputCommand { get; }

    /// <summary>把输入框里的表达式加入监视清单（重复表达式不重复添加）。</summary>
    public RelayCommand AddWatchCommand { get; }

    /// <summary>删除一条监视；参数是 <see cref="ArcDebugWatchItem"/> 本身。</summary>
    public RelayCommand<ArcDebugWatchItem> RemoveWatchCommand { get; }
}
