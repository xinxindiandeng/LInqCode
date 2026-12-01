using System.Globalization;
using LinqCode.Abstractions.Debugging;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class DebuggerViewModelTests
{
    private static readonly ILocalizer Local = LinqCode.Localization.Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

    [Fact]
    public async Task StoppedEventMapsExecutionLineAndVerifiesBreakpoints()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        tab.Breakpoints.Add(3);
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [new BreakpointSpec(3)], CancellationToken.None);
        session.RaiseStopped(3);

        Assert.True(tab.IsDebugging);
        Assert.Equal(3, tab.ExecutionLine);
        Assert.Equal(new[] { 3 }, tab.VerifiedBreakpoints);
        Assert.Equal(3, Assert.Single(debugger.Breakpoints).Line);
        Assert.True(Assert.Single(debugger.Breakpoints).Verified);
        Assert.Equal("Main  :3", Assert.Single(debugger.Frames).Display);
        debugger.Dispose();
    }

    [Fact]
    public async Task LocalsTreeLoadsCollectionElementsOnExpand()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(4);

        var scope = Assert.Single(debugger.Locals);
        var numbers = Assert.Single(scope.Children);
        Assert.Equal("numbers", numbers.Name);

        numbers.IsExpanded = true;

        Assert.Equal(3, numbers.Children.Count);
        Assert.Equal(new[] { "[0]", "[1]", "[2]" }, numbers.Children.Select(child => child.Name));
        debugger.Dispose();
    }

    [Fact]
    public async Task StartFailureSurfacesAdapterMessageInOutput()
    {
        var session = new FakeDebugSession
        {
            StartException = new DebugSessionException("未找到 netcoredbg 调试适配器。"),
        };
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await Assert.ThrowsAsync<DebugSessionException>(
            () => debugger.StartAsync(tab, Options(), [], CancellationToken.None));

        // 输出刷新合并成 50ms 窗口，测试不等窗口：显式收割一次。
        debugger.FlushOutput();

        Assert.Contains("netcoredbg", debugger.OutputText, StringComparison.Ordinal);
        Assert.False(tab.IsDebugging);
        Assert.False(debugger.IsActive);
        Assert.Equal(Local["Debug.State.Terminated"], debugger.StateText);
        debugger.Dispose();
    }

    [Fact]
    public async Task ContinueClearsExecutionLine()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(5);
        Assert.Equal(5, tab.ExecutionLine);

        await debugger.ContinueAsync();

        Assert.Equal(0, tab.ExecutionLine);
        Assert.Equal(1, session.ContinueCount);
        debugger.Dispose();
    }

    [Fact]
    public async Task WatchEvaluatesWithCurrentFrameAndDeduplicates()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(4);

        debugger.WatchExpression = "numbers.Count";
        await debugger.AddWatchAsync();

        var watch = Assert.Single(debugger.Watches);
        Assert.Equal("numbers.Count", watch.Expression);
        Assert.Equal("值(numbers.Count)", watch.Value);
        Assert.Equal("int", watch.Type);
        Assert.False(watch.IsError);
        // 输入框提交后要清空，方便连着敲下一条。
        Assert.Equal(string.Empty, debugger.WatchExpression);
        // 求值必须带当前帧号，否则适配器会按“无帧”求值、拿不到局部变量。
        var evaluation = Assert.Single(session.Evaluations);
        Assert.Equal("numbers.Count", evaluation.Expression);
        Assert.Equal(1, evaluation.FrameId);

        // 同一表达式再提交一次：不新增行，但仍会重新求值。
        debugger.WatchExpression = "numbers.Count";
        await debugger.AddWatchAsync();
        Assert.Single(debugger.Watches);
        Assert.Equal(2, session.Evaluations.Count);
        debugger.Dispose();
    }

    [Fact]
    public async Task WatchShowsAdapterErrorWithoutThrowing()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(2);

        debugger.WatchExpression = "error:notInScope";
        await debugger.AddWatchAsync();

        var watch = Assert.Single(debugger.Watches);
        Assert.True(watch.IsError);
        Assert.Equal("名称在当前上下文中不存在", watch.Value);
        // 失败时不给类型，避免界面在错误行右侧还印一个 void。
        Assert.False(watch.HasType);
        debugger.Dispose();
    }

    [Fact]
    public async Task ContinueClearsWatchValuesButKeepsThem()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(3);
        debugger.WatchExpression = "numbers";
        await debugger.AddWatchAsync();
        Assert.NotEqual("—", Assert.Single(debugger.Watches).Value);

        await debugger.ContinueAsync();

        // 表达式要留着（用户下次停下还想看），但值必须退回占位符，不能显示过期结果。
        var watch = Assert.Single(debugger.Watches);
        Assert.Equal("numbers", watch.Expression);
        Assert.Equal("—", watch.Value);
        debugger.Dispose();
    }

    [Fact]
    public async Task RunToLineForwardsCaretLineOnlyWhilePaused()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        // 运行中不理会：此时没有可恢复的线程，发过去只会被适配器拒绝。
        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        await debugger.RunToLineAsync(7);
        Assert.Empty(session.RunToLines);

        session.RaiseStopped(3);
        Assert.Equal(3, tab.ExecutionLine);

        await debugger.RunToLineAsync(7);

        Assert.Equal(new[] { 7 }, session.RunToLines);
        // 与 Continue/单步同口径：先摘掉旧执行行，等新的 stopped 事件再点亮。
        Assert.Equal(0, tab.ExecutionLine);
        debugger.Dispose();
    }

    [Fact]
    public async Task RunToLineIgnoringBreakpointsSuspendsAndRestoresBreakpoints()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        tab.Breakpoints.Add(3);
        tab.Breakpoints.Add(8);
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(
            tab,
            Options(),
            [new BreakpointSpec(3), new BreakpointSpec(8)],
            CancellationToken.None);
        session.RaiseStopped(1);

        await debugger.RunToLineIgnoringBreakpointsAsync(7);

        // 运行期间：启用集合清空，行号挂到禁用集合，调试器不会在这些行命中。
        Assert.Empty(tab.Breakpoints);
        Assert.Equal(new[] { 3, 8 }, tab.DisabledBreakpoints);
        Assert.Equal(new[] { 7 }, session.RunToLines);
        Assert.True(debugger.RestoreBreakpointsAfterStop);

        session.RaiseStopped(7);

        // 首次停下后立即恢复：断点回到启用集合、禁用集合清空。
        Assert.False(debugger.RestoreBreakpointsAfterStop);
        Assert.Equal(new[] { 3, 8 }, tab.Breakpoints);
        Assert.Empty(tab.DisabledBreakpoints);
        debugger.Dispose();
    }

    [Fact]
    public async Task SetNextStatementStaysDisabledForAdaptersWithoutGotoTargets()
    {
        // netcoredbg 的真实行为：initialize 不声明 supportsGotoTargetsRequest。
        // 菜单项必须据此置灰，而不是让用户点出一个后端的实现缺口。
        var session = new FakeDebugSession();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);
        session.RaiseStopped(3);

        Assert.False(debugger.SupportsSetNextStatement);
        Assert.False(debugger.CanSetNextStatement);

        await debugger.SetNextStatementAsync(5);

        // 命令不可用时连会话都不该被惊动（这里走的是同一道门：CanSetNextStatement）。
        Assert.Empty(session.SetNextStatementLines);
        debugger.Dispose();
    }

    [Fact]
    public async Task SetNextStatementForwardsCaretLineWhenAdapterSupportsIt()
    {
        var session = new FakeDebugSession
        {
            Capabilities = new DebugSessionCapabilities { SupportsSetNextStatement = true },
        };
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);

        // 未暂停时仍然不可用：跳转只能发生在停下来的会话里。
        Assert.False(debugger.CanSetNextStatement);

        session.RaiseStopped(3);
        Assert.True(debugger.CanSetNextStatement);

        await debugger.SetNextStatementAsync(9);

        Assert.Equal(new[] { 9 }, session.SetNextStatementLines);
        debugger.Dispose();
    }

    [Fact]
    public async Task SetNextStatementFailureIsWarnedInOutputNotThrown()
    {
        // 会话层已经判过一次能力，但适配器仍可能拒绝；此时只写输出区，绝不把暂停状态变成错误。
        var session = new FakeDebugSession
        {
            Capabilities = new DebugSessionCapabilities { SupportsSetNextStatement = true },
            RefuseSetNextStatement = true,
        };
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);
        session.RaiseStopped(3);

        await debugger.SetNextStatementAsync(9);

        // 输出刷新合并成 50ms 窗口，测试不等窗口：显式收割一次。
        debugger.FlushOutput();

        Assert.Contains("gotoTargets", debugger.OutputText, StringComparison.Ordinal);
        debugger.Dispose();
    }

    [Fact]
    public async Task TerminatedReleasesSessionAndKeepsResultsPanelVisible()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        tab.HasDebugSession = true;
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [new BreakpointSpec(2)], CancellationToken.None);
        session.RaiseStopped(2);
        Assert.Single(debugger.Breakpoints);
        session.RaiseTerminated();

        Assert.False(tab.IsDebugging);
        Assert.True(tab.HasResults);
        Assert.Empty(debugger.Breakpoints);
        Assert.Equal(1, session.DisposeCount);
        Assert.Equal(Local["Debug.State.Terminated"], debugger.StateText);
        debugger.Dispose();
    }

    [Fact]
    public async Task AdapterBreakpointEventUpdatesVerificationState()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        tab.Breakpoints.Add(7);
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [new BreakpointSpec(7)], CancellationToken.None);

        session.RaiseBreakpointsChanged(new DebugBreakpoint(7, 1, false, "模块尚未加载"));
        Assert.False(Assert.Single(debugger.Breakpoints).Verified);
        Assert.Empty(tab.VerifiedBreakpoints);

        session.RaiseBreakpointsChanged(new DebugBreakpoint(7, 1, true, null));
        Assert.True(Assert.Single(debugger.Breakpoints).Verified);
        Assert.Contains(7, tab.VerifiedBreakpoints);
        debugger.Dispose();
    }

    [Fact]
    public async Task ContinueClearsStackAndLocalsFromPreviousStop()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(3);
        Assert.NotEmpty(debugger.Frames);
        Assert.NotEmpty(debugger.Locals);

        await debugger.ContinueAsync();

        Assert.Empty(debugger.Frames);
        Assert.Empty(debugger.Locals);
        debugger.Dispose();
    }

    [Fact]
    public async Task StartLoadsSourceLinesAndHighlightsPausedLine()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab("var a = 1;\nvar b = 2;\nConsole.WriteLine(a + b);");
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(2);

        Assert.Equal(3, debugger.SourceLines.Count);
        Assert.Equal(2, Assert.Single(debugger.SourceLines, line => line.IsCurrent).Number);
        Assert.Equal(2, tab.ExecutionLine);
        debugger.Dispose();
    }

    [Fact]
    public async Task ActivateFrameRequestsEditorNavigation()
    {
        var session = new FakeDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));

        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);
        session.RaiseStopped(3);

        debugger.ActivateFrame(Assert.Single(debugger.Frames));

        Assert.Equal(3, tab.NavigationLine);
        debugger.Dispose();
    }

    [Fact]
    public void LocalValuesChangedBetweenStopsAreMarked()
    {
        var tracker = new Dictionary<string, string>(StringComparer.Ordinal);

        DebugVariableNode Create(string value) =>
            new("total", value, "int", 0, _ => Task.FromResult<IReadOnlyList<DebugVariable>>([]),
                "Locals.total", tracker);

        Assert.False(Create("0").ValueChanged);
        Assert.True(Create("3").ValueChanged);
        Assert.False(Create("3").ValueChanged);
    }

    [Fact]
    public async Task RapidBreakpointChangesAreSerialized()
    {
        // 第一次下发卡在会话里，第二次必须排队等着；并行时后发的可能先落地。
        var session = new GatedDebugSession();
        var tab = CreateTab();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));
        await debugger.StartAsync(tab, Options(), [], CancellationToken.None);

        tab.Breakpoints.Add(1);
        debugger.OnBreakpointsChanged(tab);
        await session.FirstStarted;

        tab.Breakpoints.Add(2);
        debugger.OnBreakpointsChanged(tab);
        Assert.Equal(1, session.CallCount);

        session.Release();
        await WaitForAsync(() => session.CallCount == 2);
        Assert.Equal(new[] { 1, 2 }, session.LastBreakpoints.Select(spec => spec.Line).Order().ToArray());
        debugger.Dispose();
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.Fail("等待超时：断点下发没有排队执行完。");
    }

    [Fact]
    public async Task StartCarriesExceptionTogglesIntoLaunchOptions()
    {
        var session = new FakeDebugSession();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session))
        {
            BreakOnThrow = true,
        };

        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);

        // 开关是面板自己的状态：启动时必须覆盖到参数上，否则用户勾了也不生效。
        Assert.True(session.StartOptions!.ExceptionBreakpoints.BreakOnThrow);
        Assert.False(session.StartOptions.ExceptionBreakpoints.BreakOnUnhandled);
        debugger.Dispose();
    }

    [Fact]
    public async Task TogglingExceptionBreakpointPushesToRunningSession()
    {
        var session = new FakeDebugSession();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));
        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);

        debugger.BreakOnUnhandled = true;

        // 运行中切换要立刻下发，不能等到下次启动才生效。
        var pushed = Assert.Single(session.PushedExceptionOptions);
        Assert.True(pushed.BreakOnUnhandled);
        Assert.False(pushed.BreakOnThrow);
        debugger.Dispose();
    }

    [Fact]
    public async Task ExceptionStopIsDistinguishableFromBreakpointStop()
    {
        var session = new FakeDebugSession();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));
        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);

        session.RaiseExceptionStopped(4, "System.DivideByZeroException: Attempted to divide by zero.");
        debugger.FlushOutput();

        // 异常停下和断点停下在面板上长得一样，必须靠文案区分，否则用户以为断点错位。
        Assert.Equal(Local["Debug.State.PausedException"], debugger.StateText);
        Assert.Contains("System.DivideByZeroException", debugger.OutputText, StringComparison.Ordinal);
        debugger.Dispose();
    }

    [Fact]
    public async Task ExceptionStopWithoutAdapterDetailsStillReportsAnException()
    {
        var session = new FakeDebugSession();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));
        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);

        session.RaiseExceptionStopped(4);
        debugger.FlushOutput();

        Assert.Equal(Local["Debug.State.PausedException"], debugger.StateText);
        Assert.Contains(Local["Debug.Exception.Unnamed"], debugger.OutputText, StringComparison.Ordinal);
        debugger.Dispose();
    }

    [Fact]
    public async Task BreakpointStopKeepsPlainPausedText()
    {
        var session = new FakeDebugSession();
        var debugger = new DebuggerViewModel(Local, new FakeFactory(session));
        await debugger.StartAsync(CreateTab(), Options(), [], CancellationToken.None);

        session.RaiseStopped(3);
        debugger.FlushOutput();

        Assert.Equal(Local["Debug.State.Paused"], debugger.StateText);
        Assert.DoesNotContain("异常中断", debugger.OutputText, StringComparison.Ordinal);
        debugger.Dispose();
    }

    private static QueryTabViewModel CreateTab(string code = "var numbers = new List<int> { 1, 2, 3 };") =>
        new(
            new QueryDocument(new QueryHeader(), code, hadHeader: false),
            filePath: null,
            Local);

    private static DebugLaunchOptions Options() => new()
    {
        ProgramPath = "LinqCode.Host.dll",
        SourcePath = "query.linq",
    };

    private sealed class FakeFactory : IDebugSessionFactory
    {
        private readonly IDebugSession _session;

        public FakeFactory(IDebugSession session) => _session = session;

        public IDebugSession Create() => _session;
    }

    private class FakeDebugSession : IDebugSession
    {
        public DebugState State { get; private set; } = DebugState.Idle;

        public int? CurrentThreadId { get; private set; }

        public int? CurrentLine { get; private set; }

        public int ContinueCount { get; private set; }
        public int DisposeCount { get; private set; }

        public Exception? StartException { get; init; }

        /// <summary>最近一次启动实际收到的参数（用于验证视图模型把自己的开关覆盖进去了）。</summary>
        public DebugLaunchOptions? StartOptions { get; private set; }

        /// <summary>监视求值记录：表达式 + 当时的帧号。</summary>
        public List<(string Expression, int? FrameId)> Evaluations { get; } = [];

        public event EventHandler<DebugStateChangedEventArgs>? StateChanged;

        public event EventHandler<DebugStoppedEventArgs>? Stopped;

        public event EventHandler<IReadOnlyList<DebugBreakpoint>>? BreakpointsChanged;

        public event EventHandler<DebugOutputEventArgs>? Output;

        public event EventHandler? Terminated;

        public Task<IReadOnlyList<DebugBreakpoint>> StartAsync(
            DebugLaunchOptions options,
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken)
        {
            StartOptions = options;
            if (StartException is not null)
            {
                return Task.FromException<IReadOnlyList<DebugBreakpoint>>(StartException);
            }

            State = DebugState.Running;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            return Task.FromResult<IReadOnlyList<DebugBreakpoint>>(
                breakpoints.Select(spec => new DebugBreakpoint(spec.Line, 1, true, null)).ToArray());
        }

        public virtual Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugBreakpoint>>(
                breakpoints.Select(spec => new DebugBreakpoint(spec.Line, 1, true, null)).ToArray());

        public Task ContinueAsync(CancellationToken cancellationToken)
        {
            ContinueCount++;
            State = DebugState.Running;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StepOverAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StepIntoAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StepOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <summary>「运行到光标」的记录：会话层是临时断点实现，视图模型只负责把行号递下去。</summary>
        public List<int> RunToLines { get; } = [];

        /// <summary>异常断点开关的下发记录（启动参数里的那份不算，只记运行期切换）。</summary>
        public List<DebugExceptionOptions> PushedExceptionOptions { get; } = [];

        public Task SetExceptionBreakpointsAsync(
            DebugExceptionOptions options,
            CancellationToken cancellationToken)
        {
            PushedExceptionOptions.Add(options);
            return Task.CompletedTask;
        }

        public Task RunToLineAsync(int line, CancellationToken cancellationToken)
        {
            RunToLines.Add(line);
            return Task.CompletedTask;
        }

        /// <summary>适配器声明的能力；默认 None，等价于真实 netcoredbg（不支持设置下一语句）。</summary>
        public DebugSessionCapabilities Capabilities { get; set; } = DebugSessionCapabilities.None;

        /// <summary>「设置下一语句」收到的行号，按顺序记录（命令被置灰时应当为空）。</summary>
        public List<int> SetNextStatementLines { get; } = [];

        /// <summary>模拟「声明了能力但实现层拒绝」：返回 Unsupported 而不是抛异常。</summary>
        public bool RefuseSetNextStatement { get; init; }

        public Task<DebugSetNextStatementResult> SetNextStatementAsync(
            int line,
            CancellationToken cancellationToken)
        {
            SetNextStatementLines.Add(line);
            if (!Capabilities.SupportsSetNextStatement || RefuseSetNextStatement)
            {
                return Task.FromResult(DebugSetNextStatementResult.Unsupported(DebugMessages.SetNextStatementUnsupported));
            }

            return Task.FromResult(DebugSetNextStatementResult.Success);
        }

        public Task<IReadOnlyList<DebugStackFrame>> GetStackFramesAsync(
            int? threadId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugStackFrame>>(
                [new DebugStackFrame(1, "Main", "query.linq", CurrentLine ?? 1, 1)]);

        public Task<IReadOnlyList<DebugScope>> GetScopesAsync(int frameId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugScope>>([new DebugScope(10, "Locals", false)]);

        public Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(
            int variablesReference,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugVariable>>(variablesReference == 10
                ? [new DebugVariable("numbers", "List<int> (3)", "List<int>", 11)]
                : [
                    new DebugVariable("[0]", "1", "int", 0),
                    new DebugVariable("[1]", "2", "int", 0),
                    new DebugVariable("[2]", "3", "int", 0),
                ]);

        public Task<DebugEvaluation> EvaluateAsync(
            string expression,
            int? frameId,
            CancellationToken cancellationToken)
        {
            Evaluations.Add((expression, frameId));

            // 约定：以 error: 开头的表达式模拟适配器求值失败。
            return Task.FromResult(expression.StartsWith("error:", StringComparison.Ordinal)
                ? new DebugEvaluation(expression, "名称在当前上下文中不存在", null, IsError: true)
                : new DebugEvaluation(expression, $"值({expression})", "int", IsError: false));
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            State = DebugState.Terminated;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            Terminated?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return ValueTask.CompletedTask;
        }

        public void RaiseStopped(int line)
        {
            CurrentThreadId = 1;
            CurrentLine = line;
            State = DebugState.Paused;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            Stopped?.Invoke(this, new DebugStoppedEventArgs("breakpoint", 1, true));
        }

        /// <summary>模拟「因异常停下」：reason 固定 exception，description 可空以覆盖两条提示分支。</summary>
        public void RaiseExceptionStopped(int line, string? description = null)
        {
            CurrentThreadId = 1;
            CurrentLine = line;
            State = DebugState.Paused;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            Stopped?.Invoke(this, new DebugStoppedEventArgs("exception", 1, true, description));
        }

        public void RaiseOutput(string text) =>
            Output?.Invoke(this, new DebugOutputEventArgs("console", text));

        public void RaiseBreakpointsChanged(params DebugBreakpoint[] breakpoints) =>
            BreakpointsChanged?.Invoke(this, breakpoints);

        public void RaiseTerminated()
        {
            State = DebugState.Terminated;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            Terminated?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>第一次断点下发卡住不返回，用来观察第二次是否排队。</summary>
    private sealed class GatedDebugSession : FakeDebugSession
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int CallCount { get; private set; }

        public IReadOnlyList<BreakpointSpec> LastBreakpoints { get; private set; } = [];

        public Task FirstStarted => _firstStarted.Task;

        public void Release() => _release.TrySetResult();

        public override async Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastBreakpoints = breakpoints;
            _firstStarted.TrySetResult();
            await _release.Task.ConfigureAwait(false);
            return await base.SetBreakpointsAsync(breakpoints, cancellationToken).ConfigureAwait(false);
        }
    }
}
