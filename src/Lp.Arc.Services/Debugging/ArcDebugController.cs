using System.Text;
using Lp.Abstractions.Collections;
using Lp.Abstractions.Debugging;
using Lp.Arc.Services.Documents;
using Lp.Arc.Services.Mvvm;

namespace Lp.Arc.Services.Debugging;

/// <summary>
/// 调试面板的模型：会话状态、断点、调用栈、局部变量与适配器输出都收敛在这里。
/// </summary>
/// <remarks>
/// 与 WPF 版 <c>DebuggerViewModel</c> 是同一套语义，去掉了 WPF 的 Dispatcher 依赖：
/// 跨线程回写统一走组合根注入的 <c>post</c>，离屏验收里同步执行。
/// 它只驱动「当前这一个文档」的会话——断点属于文档，会话结束就清空验证结果。
/// </remarks>
public sealed class ArcDebugController : ObservableObject, IDisposable
{
    private const int OutputLimit = 200_000;
    private const string MissingAdapterMessage =
        "未找到 netcoredbg 调试适配器。请将 netcoredbg 解压到程序目录的 netcoredbg 子目录（保留 LICENSE 与 dbgshim.dll），"
        + "或设置环境变量 LP_NETCOREDBG_PATH 指向 netcoredbg 可执行文件；"
        + "也会自动尝试 VS Code / Trae / Cursor 等编辑器扩展内置的 netcoredbg。";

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
    private string _stateText = "空闲";
    private string _outputText = string.Empty;
    private bool _isActive;
    private bool _isPaused;
    private bool _starting;
    private int _frameVersion;
    private int _executionLine;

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
    }

    /// <summary>当前会话的断点（含验证结果）。集合实例不变，内容整体替换。</summary>
    public BulkObservableCollection<ArcBreakpointItem> Breakpoints { get; } = new();

    public BulkObservableCollection<ArcDebugFrame> Frames { get; } = new();

    public BulkObservableCollection<ArcDebugVariableNode> Locals { get; } = new();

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
            }
        }
    }

    public bool CanContinue => IsActive && IsPaused;

    public bool CanPause => IsActive && !IsPaused;

    public bool CanStep => IsActive && IsPaused;

    public bool CanStop => IsActive;

    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    public string OutputText
    {
        get => _outputText;
        private set => SetProperty(ref _outputText, value);
    }

    public bool HasOutput => _outputText.Length > 0;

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

    public ArcDebugFrame? SelectedFrame
    {
        get => _selectedFrame;
        set
        {
            if (SetProperty(ref _selectedFrame, value))
            {
                _ = LoadFrameAsync(value);
            }
        }
    }

    public bool IsDebugging(ArcDocument document) => IsActive && document is not null && ReferenceEquals(_document, document);

    /// <summary>
    /// 把调试启动失败的原因写进「调试」页的适配器输出。
    /// <para>
    /// 文档层在 <see cref="ArcDocument.StartDebugAsync"/> 一开始就把输出面板切到调试页，
    /// 所以失败回执必须落在这里；只塞进结果页会被切走的页签藏住，用户看到的是空白调试面板。
    /// </para>
    /// </summary>
    public void ReportFailure(string message) => AppendOutput(message);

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

    public async Task StartAsync(
        ArcDocument document,
        DebugLaunchOptions options,
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(options);
        if (_factory is null)
        {
            throw new DebugSessionException(MissingAdapterMessage) { Code = DebugErrorCodes.AdapterNotFound };
        }

        await StopAsync().ConfigureAwait(true);

        var session = _factory.Create();
        _starting = true;
        _session = session;
        _document = document;
        _frameVersion++;
        Frames.ClearAll();
        Locals.ClearAll();
        SelectedFrame = null;
        Breakpoints.ClearAll();
        ClearOutput();
        _valueTracker.Clear();
        LoadSource(document);
        ExecutionLine = 0;
        document.VerifiedBreakpoints.ClearAll();
        document.IsDebugging = true;

        session.StateChanged += OnStateChanged;
        session.Stopped += OnStopped;
        session.BreakpointsChanged += OnBreakpointsChanged;
        session.Output += OnOutput;
        session.Terminated += OnTerminated;

        try
        {
            // 初始断点（含内部的入口断点）由 StartAsync 一次下发；返回值即用户断点的验证状态。
            var verified = await session.StartAsync(options, breakpoints, cancellationToken).ConfigureAwait(true);
            ApplyBreakpointResults(document, verified);
            if (!ReferenceEquals(_session, session))
            {
                // 目标在启动阶段就结束了：终止事件未能代管会话，这里补做释放。
                await session.DisposeAsync().ConfigureAwait(true);
            }
        }
        catch
        {
            // 错误不再写这里：rethrow 后由文档层 ReportFailure 统一回执到「调试」页，
            // 避免同一条错误既进适配器输出又进文档输出（用户会看到两遍）。
            ExecutionLine = 0;
            await session.DisposeAsync().ConfigureAwait(true);
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                _document = null;
            }

            document.IsDebugging = false;
            UpdateState(DebugState.Terminated);
            throw;
        }
        finally
        {
            _starting = false;
        }
    }

    public async Task UpdateBreakpointsAsync(ArcDocument document)
    {
        var session = _session;
        if (session is null || !IsDebugging(document))
        {
            return;
        }

        try
        {
            var specs = document.Breakpoints.Select(line => new BreakpointSpec(line)).ToArray();
            var verified = await session.SetBreakpointsAsync(specs, CancellationToken.None).ConfigureAwait(true);
            ApplyBreakpointResults(document, verified);
        }
        catch (Exception ex) when (ex is DebugSessionException or ObjectDisposedException)
        {
            // 会话刚被停掉时下发必然失败：这是预期竞态，写进适配器输出即可。
            AppendOutput(ex.Message);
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

    public async Task StopAsync()
    {
        var session = _session;
        var document = _document;
        if (session is null)
        {
            return;
        }

        // 先摘掉引用再释放：适配器停止时可能同步触发 Terminated，
        // 事件处理器看到会话仍在就会再 Dispose 一次。
        _session = null;
        _document = null;

        try
        {
            await session.StopAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (DebugSessionException)
        {
        }

        await session.DisposeAsync().ConfigureAwait(true);

        ResetDocumentState(document);
        ExecutionLine = 0;
        _valueTracker.Clear();
        UpdateState(DebugState.Terminated);
    }

    /// <summary>断点在编辑器里被增删后调用：活动会话立即下发，未启动时只留在文档上。</summary>
    public void OnBreakpointsChanged(ArcDocument document)
    {
        if (!IsDebugging(document))
        {
            return;
        }

        // 快速连点断点会发出多次下发：并行时后到的可能先执行，调试器里的断点集合就停在旧状态。
        // 串到上一次后面即可——调用方在界面线程，赋值不需要锁。
        _ = _breakpointUpdate = ChainAsync(_breakpointUpdate, document);
    }

    private async Task ChainAsync(Task previous, ArcDocument document)
    {
        try
        {
            await previous.ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 上一轮下发已把失败写进适配器输出；链不能因此断掉，否则后续断点永远不落地。
        }

        await UpdateBreakpointsAsync(document).ConfigureAwait(true);
    }

    /// <summary>把事件里的异步回调包一层兜底：投递出去的是 async void，漏网的异常会直接落到全局异常处理。</summary>
    private async Task RunGuardedAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is DebugSessionException or ObjectDisposedException or OperationCanceledException)
        {
            // 会话刚被停掉时的预期竞态：写进适配器输出即可，不能冒泡。
            AppendOutput(ex.Message);
        }
    }

    public void Dispose()
    {
        var session = _session;
        _session = null;
        var document = _document;
        _document = null;
        ResetDocumentState(document);
        if (session is null)
        {
            return;
        }

        try
        {
            Task.Run(async () =>
                {
                    try
                    {
                        await session.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (DebugSessionException)
                    {
                    }

                    await session.DisposeAsync().ConfigureAwait(false);
                })
                .Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
        }
    }

    private void RemoveBreakpoint(int line) => _document?.RemoveBreakpoint(line);

    private async Task StepAsync(Func<IDebugSession, Task> step)
    {
        if (_session is { } session && CanStep)
        {
            ExecutionLine = 0;
            await step(session).ConfigureAwait(true);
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

    private void ApplyBreakpointResults(ArcDocument document, IReadOnlyList<DebugBreakpoint> breakpoints)
    {
        var items = new List<ArcBreakpointItem>(breakpoints.Count);
        var verified = new List<int>(breakpoints.Count);
        foreach (var breakpoint in breakpoints)
        {
            items.Add(new ArcBreakpointItem(breakpoint.Line, breakpoint.Verified, breakpoint.Message));
            if (breakpoint.Verified)
            {
                verified.Add(breakpoint.Line);
            }
        }

        Breakpoints.ReplaceAll(items);
        document.VerifiedBreakpoints.ReplaceAll(verified);
    }

    private async Task LoadFrameAsync(ArcDebugFrame? frame)
    {
        var session = _session;
        var version = ++_frameVersion;
        Locals.ClearAll();
        if (session is null || frame is null)
        {
            return;
        }

        IReadOnlyList<DebugScope> scopes;
        try
        {
            scopes = await session.GetScopesAsync(frame.Id, CancellationToken.None).ConfigureAwait(true);
        }
        catch (DebugSessionException ex)
        {
            AppendOutput(ex.Message);
            return;
        }

        if (version != _frameVersion)
        {
            return;
        }

        _post(() =>
        {
            if (version != _frameVersion)
            {
                return;
            }

            var nodes = new List<ArcDebugVariableNode>(scopes.Count);
            ArcDebugVariableNode? primary = null;
            // 只对栈顶帧做「值变化」对比：切换帧看到的是另一套变量，不应被误标。
            var tracker = Frames.Count == 0 || ReferenceEquals(frame, Frames[0]) ? _valueTracker : null;
            foreach (var scope in scopes)
            {
                var node = ArcDebugVariableNode.CreateScope(scope, LoadVariablesAsync, tracker);
                nodes.Add(node);
                primary ??= node;
            }

            Locals.ReplaceAll(nodes);
            if (primary is not null)
            {
                primary.IsExpanded = true;
            }
        });
    }

    private Task<IReadOnlyList<DebugVariable>> LoadVariablesAsync(int reference)
    {
        var session = _session;
        return session is null
            ? Task.FromResult<IReadOnlyList<DebugVariable>>(Array.Empty<DebugVariable>())
            : session.GetVariablesAsync(reference, CancellationToken.None);
    }

    private async Task RefreshFramesAsync()
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        IReadOnlyList<DebugStackFrame> frames;
        try
        {
            frames = await session.GetStackFramesAsync(session.CurrentThreadId, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (DebugSessionException ex)
        {
            AppendOutput(ex.Message);
            return;
        }

        _post(() =>
        {
            var items = new List<ArcDebugFrame>(frames.Count);
            for (var index = 0; index < frames.Count; index++)
            {
                items.Add(new ArcDebugFrame(frames[index], index));
            }

            Frames.ReplaceAll(items);
            SelectedFrame = Frames.Count > 0 ? Frames[0] : null;
        });
    }

    private void OnStateChanged(object? sender, DebugStateChangedEventArgs e) => _post(() => UpdateState(e.State));

    private void OnBreakpointsChanged(object? sender, IReadOnlyList<DebugBreakpoint> breakpoints) =>
        _post(() =>
        {
            if (_document is { } document)
            {
                ApplyBreakpointResults(document, breakpoints);
            }
        });

    private void OnStopped(object? sender, DebugStoppedEventArgs e) => _post(() => _ = RunGuardedAsync(async () =>
    {
        UpdateState(DebugState.Paused);
        if (_session is { } session)
        {
            ExecutionLine = session.CurrentLine ?? 0;
        }

        await RefreshFramesAsync().ConfigureAwait(true);
    }));

    private void OnTerminated(object? sender, EventArgs e) => _post(() => _ = RunGuardedAsync(async () =>
    {
        var document = _document;
        var session = _session;
        _session = null;
        _document = null;
        ResetDocumentState(document);
        ExecutionLine = 0;
        _valueTracker.Clear();
        ClearPausedState();
        UpdateState(DebugState.Terminated);

        if (session is not null && !_starting)
        {
            try
            {
                await session.DisposeAsync().ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (DebugSessionException)
            {
            }
        }
    }));

    private void OnOutput(object? sender, DebugOutputEventArgs e) => _post(() => AppendOutput(e.Text));

    private void ResetDocumentState(ArcDocument? document)
    {
        // 会话结束即清空面板断点列表：它展示的是「当前会话的验证结果」。
        Breakpoints.ClearAll();
        if (document is null)
        {
            return;
        }

        document.ExecutionLine = 0;
        document.IsDebugging = false;
        document.VerifiedBreakpoints.ClearAll();
    }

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
            DebugState.Starting => "启动中…",
            DebugState.Running => "运行中…",
            DebugState.Paused => "已暂停",
            DebugState.Terminated => "已停止",
            _ => "空闲",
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

    /// <summary>输出合并窗口：窗口内的多条输出合并成一次全量刷新，避免每条都整段重绑。</summary>
    private static readonly TimeSpan OutputFlushWindow = TimeSpan.FromMilliseconds(50);

    private void AppendOutput(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        bool startedPump;
        lock (_outputLock)
        {
            _output.Append(text);
            if (_output.Length > OutputLimit)
            {
                _output.Remove(0, _output.Length - OutputLimit);
            }

            _outputDirty = true;
            startedPump = ArmOutputFlushLocked();
        }

        if (!startedPump)
        {
            return;
        }

        // 刷新泵：窗口期满取一次快照；期间的新输出只置脏位，由泵循环继续收割。
        // 快照在后台线程生成，但绑定属性必须切回界面线程写——WPF 版用 Dispatcher.Post，
        // Arc 用组合根注入的 post。直接在这里写会让 Avalonia 抛跨线程异常，
        // 而这里又是在无人 await 的 Task.Run 里，异常被吞掉后调试输出区永远空白。
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(OutputFlushWindow).ConfigureAwait(false);
                string? text = null;
                lock (_outputLock)
                {
                    if (!_outputDirty)
                    {
                        _outputFlushArmed = false;
                        break;
                    }

                    _outputDirty = false;
                    text = _output.ToString();
                }

                var snapshot = text!;
                _post(() =>
                {
                    OutputText = snapshot;
                    RaisePropertyChanged(nameof(HasOutput));
                });
            }
        });
    }

    /// <summary>必须在 <see cref="_outputLock"/> 内调用。返回 true 表示本次调用负责启动泵。</summary>
    private bool ArmOutputFlushLocked()
    {
        if (_outputFlushArmed)
        {
            return false;
        }

        _outputFlushArmed = true;
        return true;
    }

    /// <summary>
    /// 立即收割脏输出（不等 50ms 合并窗口）。单测的确定性时序点：
    /// 与刷新泵并发时最多多做一次通知，无副作用。
    /// </summary>
    internal void FlushOutput()
    {
        string? text;
        lock (_outputLock)
        {
            if (!_outputDirty)
            {
                return;
            }

            _outputDirty = false;
            text = _output.ToString();
        }

        // 与刷新泵同构：收割可以发生在任意线程，写绑定属性一律切回界面线程。
        var snapshot = text!;
        _post(() =>
        {
            OutputText = snapshot;
            RaisePropertyChanged(nameof(HasOutput));
        });
    }

    private void ClearOutput()
    {
        lock (_outputLock)
        {
            _output.Clear();
            _outputDirty = false;
        }

        OutputText = string.Empty;
        RaisePropertyChanged(nameof(HasOutput));
    }
}