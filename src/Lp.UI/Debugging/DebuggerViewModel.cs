using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Lp.Abstractions.Collections;
using Lp.Abstractions.Debugging;
using Lp.Localization;
using Lp.UI.Mvvm;
using Lp.UI.Shell;

namespace Lp.UI.Debugging;

/// <summary>调试面板视图模型：会话状态、断点、调用栈、局部变量与输出都收敛在这里。</summary>
public sealed class DebuggerViewModel : ObservableObject, IDisposable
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
    }

    public event EventHandler? StateChanged;

    public BulkObservableCollection<DebugBreakpointItem> Breakpoints { get; } = new();

    public BulkObservableCollection<DebugFrameItem> Frames { get; } = new();

    public BulkObservableCollection<DebugVariableNode> Locals { get; } = new();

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

    /// <summary>输出区是否展开；折叠后源码/堆栈区拿回整块高度。</summary>
    public bool IsOutputVisible
    {
        get => _isOutputVisible;
        set => SetProperty(ref _isOutputVisible, value);
    }

    public bool IsBreakpointsVisible
    {
        get => _isBreakpointsVisible;
        set
        {
            if (SetProperty(ref _isBreakpointsVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    public bool IsCallStackVisible
    {
        get => _isCallStackVisible;
        set
        {
            if (SetProperty(ref _isCallStackVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    public bool IsSourceVisible
    {
        get => _isSourceVisible;
        set
        {
            if (SetProperty(ref _isSourceVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    public bool IsLocalsVisible
    {
        get => _isLocalsVisible;
        set
        {
            if (SetProperty(ref _isLocalsVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    /// <summary>左列整体是否占位（断点/调用堆栈都隐藏时收掉整列）。</summary>
    public bool IsLeftColumnVisible => IsBreakpointsVisible || IsCallStackVisible;

    public bool ShowLeftSplitter => IsLeftColumnVisible && IsSourceVisible;

    public bool ShowRightSplitter => IsSourceVisible && IsLocalsVisible;

    public bool ShowStackSplitter => IsBreakpointsVisible && IsCallStackVisible;

    private void NotifyLayout()
    {
        OnPropertyChanged(nameof(IsLeftColumnVisible));
        OnPropertyChanged(nameof(ShowLeftSplitter));
        OnPropertyChanged(nameof(ShowRightSplitter));
        OnPropertyChanged(nameof(ShowStackSplitter));
    }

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

    public DebugFrameItem? SelectedFrame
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

    public bool IsDebuggingTab(QueryTabViewModel? tab) => IsActive && tab is not null && ReferenceEquals(_tab, tab);

    /// <summary>双击调用栈帧：把编辑器定位到该帧所在行（宿主内部帧的行号越界时由 GoToLine 自行忽略）。</summary>
    public void ActivateFrame(DebugFrameItem? frame)
    {
        if (frame is { Line: > 0 } && _tab is { } tab)
        {
            Navigate(tab, frame.Line);
        }
    }

    /// <summary>双击断点列表项：把编辑器定位到断点行。</summary>
    public void ActivateBreakpoint(DebugBreakpointItem? breakpoint)
    {
        if (breakpoint is not null && _tab is { } tab)
        {
            Navigate(tab, breakpoint.Line);
        }
    }

    private static void Navigate(QueryTabViewModel tab, int line)
    {
        // 先归零再赋值：同一行重复双击也要重新定位（DP 值不变不会触发回调）。
        tab.NavigationLine = 0;
        tab.NavigationLine = line;
    }

    private void LoadSource(QueryTabViewModel tab)
    {
        var lines = tab.Code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var rows = new List<DebugSourceLine>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            rows.Add(new DebugSourceLine(i + 1, lines[i]));
        }

        SourceLines.ReplaceAll(rows);
    }

    public async Task StartAsync(
        QueryTabViewModel tab,
        DebugLaunchOptions options,
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(options);
        if (_factory is null)
        {
            throw new DebugSessionException(NetCoreDbgMissingMessage) { Code = DebugErrorCodes.AdapterNotFound };
        }

        await StopAsync().ConfigureAwait(true);

        var session = _factory.Create();
        _starting = true;
        _session = session;
        _tab = tab;
        _frameVersion++;
        Frames.ClearAll();
        Locals.ClearAll();
        SelectedFrame = null;
        Breakpoints.ClearAll();
        ClearOutput();
        _valueTracker.Clear();
        LoadSource(tab);
        ExecutionLine = 0;
        tab.IsDebugging = true;
        tab.VerifiedBreakpoints.ClearAll();

        session.StateChanged += OnStateChanged;
        session.Stopped += OnStopped;
        session.BreakpointsChanged += OnBreakpointsChanged;
        session.Output += OnOutput;
        session.Terminated += OnTerminated;

        try
        {
            // 初始断点（含内部的入口断点）由 StartAsync 一次下发，返回值即用户断点的验证状态。
            // 这里不能再补一次 SetBreakpointsAsync：那会提前撤掉入口断点，“先停在第一行”就失效了。
            var verified = await session.StartAsync(options, breakpoints, cancellationToken).ConfigureAwait(true);
            ApplyBreakpointResults(tab, verified);
            if (!ReferenceEquals(_session, session))
            {
                // 目标在启动阶段就已结束：终止事件未能代管会话，这里补做释放。
                await session.DisposeAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppendOutput(ex.Message);
            ExecutionLine = 0;
            await session.DisposeAsync().ConfigureAwait(true);
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                _tab = null;
            }

            tab.IsDebugging = false;
            UpdateState(DebugState.Terminated);
            throw;
        }
        finally
        {
            _starting = false;
        }
    }

    public async Task UpdateBreakpointsAsync(QueryTabViewModel tab)
    {
        var session = _session;
        if (session is null || !IsDebuggingTab(tab))
        {
            return;
        }

        try
        {
            var specs = tab.Breakpoints.Select(line => new BreakpointSpec(line)).ToArray();
            var verified = await session.SetBreakpointsAsync(specs, CancellationToken.None).ConfigureAwait(true);
            ApplyBreakpointResults(tab, verified);
        }
        catch (Exception ex) when (ex is DebugSessionException or ObjectDisposedException)
        {
            // 会话刚被停掉时下发必然失败：这是预期竞态，写进适配器输出即可。
            AppendOutput(ex.Message);
        }
    }

    /// <summary>断点在编辑器里被增删后调用：串行下发，避免快速连点时后发请求先落地。</summary>
    public void OnBreakpointsChanged(QueryTabViewModel tab)
    {
        if (!IsDebuggingTab(tab))
        {
            return;
        }

        _ = _breakpointUpdate = ChainBreakpointUpdateAsync(_breakpointUpdate, tab);
    }

    private async Task ChainBreakpointUpdateAsync(Task previous, QueryTabViewModel tab)
    {
        try
        {
            await previous.ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 上一轮下发已把失败写进适配器输出；链不能因此断掉，否则后续断点永远不落地。
        }

        await UpdateBreakpointsAsync(tab).ConfigureAwait(true);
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
        // 先记住 tab：Terminated 事件是异步派发的，回调里 _tab 可能已被清空。
        var tab = _tab;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.StopAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (DebugSessionException)
        {
        }

        await session.DisposeAsync().ConfigureAwait(true);
        if (ReferenceEquals(_session, session))
        {
            _session = null;
            _tab = null;
        }

        ResetTabState(tab);
        ExecutionLine = 0;
        _valueTracker.Clear();
        UpdateState(DebugState.Terminated);
    }

    public void Dispose()
    {
        var session = _session;
        _session = null;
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

    private void RemoveBreakpoint(int line)
    {
        if (_tab is { } tab)
        {
            tab.Breakpoints.Remove(line);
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

    private void ApplyBreakpointResults(QueryTabViewModel tab, IReadOnlyList<DebugBreakpoint> breakpoints)
    {
        var items = new List<DebugBreakpointItem>(breakpoints.Count);
        var verified = new List<int>(breakpoints.Count);
        foreach (var breakpoint in breakpoints)
        {
            items.Add(new DebugBreakpointItem(breakpoint.Line, breakpoint.Verified, breakpoint.Message));
            if (breakpoint.Verified)
            {
                verified.Add(breakpoint.Line);
            }
        }

        Breakpoints.ReplaceAll(items);
        tab.VerifiedBreakpoints.ReplaceAll(verified);
    }

    private async Task LoadFrameAsync(DebugFrameItem? frame)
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

        var nodes = new List<DebugVariableNode>(scopes.Count);
        DebugVariableNode? primary = null;
        // 只对当前栈顶帧做“值变化”对比：手动切换帧看到的是另一套变量，不应该被误标。
        var tracker = Frames.Count == 0 || ReferenceEquals(frame, Frames[0]) ? _valueTracker : null;
        foreach (var scope in scopes)
        {
            var node = DebugVariableNode.CreateScope(scope, LoadVariablesAsync, tracker);
            nodes.Add(node);
            primary ??= node;
        }

        Locals.ReplaceAll(nodes);
        if (primary is not null)
        {
            primary.IsExpanded = true;
        }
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

        var items = new List<DebugFrameItem>(frames.Count);
        for (var index = 0; index < frames.Count; index++)
        {
            items.Add(new DebugFrameItem(frames[index], index));
        }

        Frames.ReplaceAll(items);
        SelectedFrame = Frames.Count > 0 ? Frames[0] : null;
    }

    private void OnStateChanged(object? sender, DebugStateChangedEventArgs e) => Post(() => UpdateState(e.State));

    private void OnBreakpointsChanged(object? sender, IReadOnlyList<DebugBreakpoint> breakpoints) =>
        Post(() =>
        {
            if (_tab is { } tab)
            {
                ApplyBreakpointResults(tab, breakpoints);
            }
        });

    private void OnStopped(object? sender, DebugStoppedEventArgs e) => Post(() => _ = RunGuardedAsync(async () =>
    {
        UpdateState(DebugState.Paused);
        if (_session is { } session)
        {
            ExecutionLine = session.CurrentLine ?? 0;
        }

        await RefreshFramesAsync();
    }));

    private void OnTerminated(object? sender, EventArgs e) => Post(() => _ = RunGuardedAsync(async () =>
    {
        var tab = _tab;
        var session = _session;
        _session = null;
        _tab = null;
        ResetTabState(tab);
        ExecutionLine = 0;
        _valueTracker.Clear();
        ClearPausedState();
        UpdateState(DebugState.Terminated);

        if (session is not null)
        {
            // 启动阶段尚未结束时由 StartAsync 负责释放，避免提前销毁正在使用的取消令牌。
            if (!_starting)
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
        }
    }));

    private void OnOutput(object? sender, DebugOutputEventArgs e) => Post(() => AppendOutput(e.Text));

    private void ResetTabState(QueryTabViewModel? tab)
    {
        // 会话结束即清空断点列表：面板里的断点是“当前会话的验证结果”，
        // 会话结束后继续展示会让人以为查询上还有断点。
        Breakpoints.ClearAll();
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

    /// <summary>输出合并窗口：窗口内多条输出合并成一次全量刷新，避免每条输出都整段重绑（O(n²)）。</summary>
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
            if (_outputFlushArmed)
            {
                startedPump = false;
            }
            else
            {
                _outputFlushArmed = true;
                startedPump = true;
            }
        }

        if (!startedPump)
        {
            return;
        }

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

                // 刷新走调度器（绑定目标在 UI 线程），快照在后台线程生成。
                Post(() => OutputText = text!);
            }
        });
    }

    /// <summary>立即收割脏输出（不等合并窗口）；单测的确定性时序点。</summary>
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

        Post(() => OutputText = text!);
    }

    private void ClearOutput()
    {
        lock (_outputLock)
        {
            _output.Clear();
            _outputDirty = false;
        }

        OutputText = string.Empty;
    }

    private void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(action);
    }

    private void Post(Func<Task> action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _ = action();
            return;
        }

        dispatcher.BeginInvoke(new Action(() => _ = action()));
    }

    private const string NetCoreDbgMissingMessage =
        "未找到 netcoredbg 调试适配器。请将 netcoredbg 解压到程序目录的 netcoredbg 子目录（保留 LICENSE 与 dbgshim.dll），"
        + "或设置环境变量 LP_NETCOREDBG_PATH 指向 netcoredbg 可执行文件；"
        + "也会自动尝试 VS Code / Trae / Cursor 等编辑器扩展内置的 netcoredbg。";
}

public sealed class DebugFrameItem
{
    public DebugFrameItem(DebugStackFrame frame, int index)
    {
        Id = frame.Id;
        Name = frame.Name;
        FilePath = frame.FilePath;
        Line = frame.Line;
        Index = index;
    }

    public int Id { get; }

    public string Name { get; }

    public string? FilePath { get; }

    public int Line { get; }

    /// <summary>栈序号（0 为当前帧），dnspy 风格显示在左侧。</summary>
    public int Index { get; }

    public bool IsTop => Index == 0;

    /// <summary>1 基栈序号，仅用于展示。</summary>
    public int Number => Index + 1;

    /// <summary>位置列：无源码的宿主内部帧显示 [外部代码]。</summary>
    public string Location => Line > 0
        ? $"{System.IO.Path.GetFileName(FilePath)}:{Line}"
        : string.IsNullOrEmpty(FilePath) ? "[外部代码]" : string.Empty;

    public string Display => Line > 0 ? $"{Name}  :{Line}" : Name;
}

public sealed class DebugBreakpointItem
{
    public DebugBreakpointItem(int line, bool verified, string? message)
    {
        Line = line;
        Verified = verified;
        Message = message;
    }

    public int Line { get; }

    public bool Verified { get; }

    public string? Message { get; }

    public string Display => Verified ? $"● {Line}" : $"○ {Line}";

    public string? ToolTip => Message;
}

/// <summary>调试面板里的一行源码；IsCurrent 供当前执行行高亮。</summary>
public sealed class DebugSourceLine : ObservableObject
{
    private bool _isCurrent;

    public DebugSourceLine(int number, string text)
    {
        Number = number;
        Text = text;
    }

    public int Number { get; }

    public string Text { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }
}
