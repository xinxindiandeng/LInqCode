using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Documents;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 调试面板模型：会话事件如何落到断点、执行行、调用栈与文档状态上。
/// </summary>
/// <remarks>
/// 用假会话替代 netcoredbg：这里验的是「服务层的编排」，适配器协议由 LinqCode.Debugger.Tests 覆盖。
/// <c>post</c> 同步执行，事件回调不需要消息循环。
/// </remarks>
public sealed class ArcDebugControllerTests
{
    [Fact]
    public async Task StartPublishesSourceAndVerifiedBreakpoints()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        document.ToggleBreakpoint(2);

        await document.StartDebugAsync();

        Assert.True(document.IsDebugging);
        Assert.Equal(2, document.Debug.SourceLines.Count);
        var breakpoint = Assert.Single(document.Debug.Breakpoints);
        Assert.Equal(2, breakpoint.Line);
        Assert.True(breakpoint.Verified);
        Assert.Contains(2, document.VerifiedBreakpoints);
        Assert.Single(session.StartedWith);
        Assert.Equal("调试中…", document.StatusText);
        Assert.False(document.RunCommand.CanExecute(null));
    }

    [Fact]
    public async Task StoppedUpdatesExecutionLineFramesAndLocals()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        session.StopAt(2, new DebugStackFrame(7, "Main", "query.linq", 2, 1));
        session.RaiseOutput("stdout", "hello");
        // 输出刷新合并成 50ms 窗口，测试不等窗口：显式收割一次。
        document.Debug.FlushOutput();

        Assert.True(document.Debug.IsPaused);
        Assert.Equal(2, document.Debug.ExecutionLine);
        Assert.Equal(2, document.ExecutionLine);
        Assert.True(document.Debug.SourceLines[1].IsCurrent);
        var frame = Assert.Single(document.Debug.Frames);
        Assert.Same(frame, document.Debug.SelectedFrame);
        Assert.Single(document.Debug.Locals);
        Assert.Contains("hello", document.Debug.OutputText, StringComparison.Ordinal);
        Assert.True(document.Debug.HasOutput);
        Assert.True(document.Debug.ContinueCommand.CanExecute(null));
        Assert.True(document.Debug.StepOverCommand.CanExecute(null));
    }

    [Fact]
    public async Task BreakpointChangeWhileActiveIsPushedToSession()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();
        document.ToggleBreakpoint(2);

        document.ToggleBreakpoint(1);

        Assert.Equal(new[] { 1, 2 }, session.LastSetBreakpoints.Select(spec => spec.Line).Order().ToArray());
        Assert.Contains(1, document.VerifiedBreakpoints);
        Assert.Contains(2, document.VerifiedBreakpoints);

        document.Debug.RemoveBreakpointCommand.Execute(2);
        Assert.DoesNotContain(2, document.Breakpoints);
    }

    [Fact]
    public async Task StopClearsSessionStateOnDocument()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();
        session.StopAt(2, new DebugStackFrame(7, "Main", "query.linq", 2, 1));

        await document.StopDebugAsync();

        Assert.False(document.IsDebugging);
        Assert.Equal(0, document.ExecutionLine);
        Assert.False(document.Debug.IsActive);
        Assert.Equal("已停止", document.Debug.StateText);
        Assert.Empty(document.Debug.Breakpoints);
        Assert.Empty(document.Debug.Frames);
        Assert.Empty(document.VerifiedBreakpoints);
        Assert.Equal(1, session.StopCount);
        Assert.Equal(1, session.DisposeCount);
        Assert.True(document.RunCommand.CanExecute(null));
    }

    [Fact]
    public async Task RunToCursorWhilePausedForwardsLineToSession()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();
        session.StopAt(1, new DebugStackFrame(7, "Main", "query.linq", 1, 1));
        Assert.Equal(1, document.Debug.ExecutionLine);

        await document.RunToCursorAsync(2);

        Assert.Equal(new[] { 2 }, session.RunToLines);
        // 与单步同口径：先摘掉旧执行行，等新的 stopped 事件再把标记点亮。
        Assert.Equal(0, document.Debug.ExecutionLine);
    }

    [Fact]
    public async Task RunToCursorBeforeStartLaunchesWithCursorLine()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));

        // 未启动时不该走会话的 RunToLineAsync，而是把光标行当成启动时的入口断点坐标。
        await document.RunToCursorAsync(2);

        Assert.True(document.IsDebugging);
        Assert.Empty(session.RunToLines);
        Assert.Equal(2, session.LastOptions!.RunToLine);
        Assert.Equal("调试中…", document.StatusText);
    }

    [Fact]
    public async Task SetNextStatementIsDisabledWhenAdapterLacksGotoTargets()
    {
        // netcoredbg 不声明 supportsGotoTargetsRequest：菜单项必须置灰，点了也不能惊动会话。
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();
        session.StopAt(1, new DebugStackFrame(7, "Main", "query.linq", 1, 1));

        Assert.False(document.Debug.SupportsSetNextStatement);
        Assert.False(document.Debug.CanSetNextStatement);

        await document.SetNextStatementAsync(2);

        Assert.Empty(session.SetNextStatementLines);
    }

    [Fact]
    public async Task SetNextStatementForwardsLineOnlyWhilePausedWithCapability()
    {
        var session = new FakeDebugSession
        {
            Capabilities = new DebugSessionCapabilities { SupportsSetNextStatement = true },
        };
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        // 运行中不可用：跳转只对停下来的会话有意义。
        Assert.False(document.Debug.CanSetNextStatement);

        session.StopAt(1, new DebugStackFrame(7, "Main", "query.linq", 1, 1));
        Assert.True(document.Debug.CanSetNextStatement);

        await document.SetNextStatementAsync(2);

        Assert.Equal(new[] { 2 }, session.SetNextStatementLines);
    }

    [Fact]
    public async Task WatchEvaluatesWithCurrentFrame()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        session.StopAt(3, new DebugStackFrame(7, "Main", "query.linq", 3, 1));

        document.Debug.WatchExpression = "x * 2";
        await document.Debug.AddWatchAsync();

        var watch = Assert.Single(document.Debug.Watches);
        Assert.Equal("x * 2", watch.Expression);
        Assert.Equal("值(x * 2)", watch.Value);
        Assert.False(watch.IsError);
        Assert.True(document.Debug.HasWatches);
        // 求值必须带当前帧号：没有帧号就拿不到局部变量。
        var evaluation = Assert.Single(session.Evaluations);
        Assert.Equal("x * 2", evaluation.Expression);
        Assert.Equal(7, evaluation.FrameId);
        // 提交后输入框清空，方便连着敲下一条。
        Assert.Equal(string.Empty, document.Debug.WatchExpression);
    }

    [Fact]
    public async Task WatchErrorShowsMessageAndContinueClearsValue()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        session.StopAt(2, new DebugStackFrame(7, "Main", "query.linq", 2, 1));

        document.Debug.WatchExpression = "error:notInScope";
        await document.Debug.AddWatchAsync();

        var watch = Assert.Single(document.Debug.Watches);
        Assert.True(watch.IsError);
        Assert.Equal("未找到当前上下文的名称", watch.Value);
        Assert.False(watch.HasType);

        // 再加一条正常表达式，然后继续运行：表达式都留着，但值必须退回占位符。
        document.Debug.WatchExpression = "y";
        await document.Debug.AddWatchAsync();
        Assert.Equal(2, document.Debug.Watches.Count);

        await document.Debug.ContinueAsync();

        Assert.Equal("—", document.Debug.Watches[0].Value);
        Assert.Equal("—", document.Debug.Watches[1].Value);
        Assert.False(document.Debug.Watches[1].IsError);
    }

    [Fact]
    public async Task WatchRemovesSelectedRow()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();
        session.StopAt(2, new DebugStackFrame(7, "Main", "query.linq", 2, 1));

        document.Debug.WatchExpression = "a";
        await document.Debug.AddWatchAsync();
        document.Debug.WatchExpression = "b";
        await document.Debug.AddWatchAsync();

        document.Debug.RemoveWatchCommand.Execute(document.Debug.Watches[0]);

        var remaining = Assert.Single(document.Debug.Watches);
        Assert.Equal("b", remaining.Expression);
        Assert.True(document.Debug.HasWatches);
    }

    [Fact]
    public async Task MissingFactoryReportsAdapterNotFound()
    {
        var document = Create(factory: null);

        await document.StartDebugAsync();

        Assert.False(document.IsDebugging);
        Assert.Equal("调试不可用", document.StatusText);
        Assert.True(document.HasError);
        var error = Assert.IsType<LinqCode.Arc.Services.Results.ErrorResult>(Assert.Single(document.Results));
        Assert.Equal("调试不可用", error.Title);
    }

    [Fact]
    public async Task StartFailureReceiptIsVisibleOnDebugTab()
    {
        // netcoredbg 缺失这类启动失败：界面已切到「调试」页，失败原因必须写进调试页输出，
        // 不能只塞进「结果」页——那样用户看到的是一个空白的调试面板。
        var document = Create(new ThrowingStartSessionFactory());

        await document.StartDebugAsync();
        document.Debug.FlushOutput();

        Assert.False(document.IsDebugging);
        Assert.Contains("未找到 netcoredbg", document.Debug.OutputText, StringComparison.Ordinal);
        Assert.Contains("调试启动失败", document.Debug.OutputText, StringComparison.Ordinal);
        Assert.Equal("已停止", document.Debug.StateText);
    }

    [Fact]
    public void OutputFlushIsPostedBackToUiThread()
    {
        // Avalonia 禁止后台线程写绑定属性；输出刷新必须经组合根注入的 post 回写。
        var postCount = 0;
        var controller = new ArcDebugController(null, _ => postCount++);

        controller.ReportFailure("适配器输出");
        controller.FlushOutput();

        Assert.True(postCount >= 1, "输出刷新没有走注入的 post，跨线程写会让调试输出区永久空白。");
    }

    [Fact]
    public async Task OutputLinesFollowOutputText()
    {
        // 输出区改行渲染后，文本与行列表必须同源：失败回执落地时两边同时有内容，错误行带标记。
        var document = Create(new ThrowingStartSessionFactory());

        await document.StartDebugAsync();
        document.Debug.FlushOutput();

        Assert.NotEmpty(document.Debug.OutputLines);
        Assert.Contains(document.Debug.OutputLines, line => line.IsError
            && line.Text.Contains("调试启动失败", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildOutputLinesSplitsAndFlagsErrors()
    {
        // \r\n 与 \n 混排、空行、末尾换行不产生多余空行；关键词行标红。
        var lines = ArcDebugController.BuildOutputLines(
            "hello\r\nerror CS1002: 应输入;\r\n\r\n第二次运行完成\n");

        Assert.Equal(4, lines.Count);
        Assert.False(lines[0].IsError);
        Assert.Equal("hello", lines[0].Text);
        Assert.True(lines[1].IsError);
        Assert.Equal(string.Empty, lines[2].Text);
        Assert.False(lines[2].IsError);
        Assert.Equal("第二次运行完成", lines[3].Text);
    }

    [Fact]
    public void BuildOutputLinesKeepsOnlyTailWhenOverLimit()
    {
        // 上限之外丢最前面的行：输出区是「跟随最新输出」的视图，不是全文查看器。
        var text = string.Join(
            "\n",
            Enumerable.Range(1, ArcDebugController.OutputLineLimit + 50).Select(index => $"line {index}"));

        var lines = ArcDebugController.BuildOutputLines(text);

        Assert.Equal(ArcDebugController.OutputLineLimit, lines.Count);
        Assert.Equal("line 51", lines[0].Text);
        Assert.Equal($"line {ArcDebugController.OutputLineLimit + 50}", lines[^1].Text);
    }

    [Fact]
    public async Task RapidBreakpointChangesAreSerialized()
    {
        // 第一次下发卡在会话里，第二次必须排队等着，不能并行打到调试器上（否则后发的可能先落地）。
        var session = new GatedDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        document.ToggleBreakpoint(1);
        await session.FirstStarted;

        document.ToggleBreakpoint(2);
        Assert.Equal(1, session.CallCount);

        session.Release();
        await WaitForAsync(() => session.CallCount == 2);
        Assert.Equal([1, 2], session.LastSetBreakpoints.Select(spec => spec.Line).Order().ToArray());
    }

    [Fact]
    public async Task FailedBreakpointUpdateDoesNotPoisonQueue()
    {
        // 一次下发抛非预期异常后，后续断点仍然要落地：串行链不能就此断开。
        var session = new FlakyDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        document.ToggleBreakpoint(1);
        await WaitForAsync(() => session.CallCount == 1);
        document.ToggleBreakpoint(2);

        await WaitForAsync(() => session.CallCount == 2);
        Assert.Equal([1, 2], session.LastSetBreakpoints.Select(spec => spec.Line).Order().ToArray());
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
        var document = Create(new FakeDebugSessionFactory(session));
        document.Debug.BreakOnThrow = true;

        await document.StartDebugAsync();

        // 与 WPF 版同口径：开关由控制器覆盖到启动参数上，文档层不必知道有两个开关。
        Assert.True(session.LastOptions!.ExceptionBreakpoints.BreakOnThrow);
        Assert.False(session.LastOptions.ExceptionBreakpoints.BreakOnUnhandled);
    }

    [Fact]
    public async Task TogglingExceptionBreakpointPushesToRunningSession()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        document.Debug.BreakOnUnhandled = true;

        var pushed = Assert.Single(session.PushedExceptionOptions);
        Assert.True(pushed.BreakOnUnhandled);
        Assert.False(pushed.BreakOnThrow);
    }

    [Fact]
    public async Task ExceptionStopIsDistinguishableFromBreakpointStop()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        session.StopAtException(2, "System.DivideByZeroException: Attempted to divide by zero.");
        document.Debug.FlushOutput();

        Assert.Equal("已暂停（异常）", document.Debug.StateText);
        Assert.Contains("System.DivideByZeroException", document.Debug.OutputText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExceptionStopWithoutAdapterDetailsStillReportsAnException()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        session.StopAtException(2);
        document.Debug.FlushOutput();

        Assert.Equal("已暂停（异常）", document.Debug.StateText);
        Assert.Contains("异常", document.Debug.OutputText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BreakpointStopKeepsPlainPausedText()
    {
        var session = new FakeDebugSession();
        var document = Create(new FakeDebugSessionFactory(session));
        await document.StartDebugAsync();

        session.StopAt(2);
        document.Debug.FlushOutput();

        Assert.Equal("已暂停", document.Debug.StateText);
    }

    private static ArcDocument Create(IDebugSessionFactory? factory) =>
        new(
            new StubCompiler(QueryDoubles.Success()),
            new StubSessionFactory(_ => Task.CompletedTask),
            QueryDoubles.Options,
            post: action => action(),
            code: "var x = 1;\nvar y = 2;",
            debugFactory: factory);

    private sealed class FakeDebugSessionFactory(FakeDebugSession session) : IDebugSessionFactory
    {
        public IDebugSession Create() => session;
    }

    /// <summary>模拟 netcoredbg 适配器缺失：会话在 StartAsync 内部解析适配器失败。</summary>
    private sealed class ThrowingStartSessionFactory : IDebugSessionFactory
    {
        public IDebugSession Create() => new ThrowingStartSession();
    }

    private sealed class ThrowingStartSession : FakeDebugSession
    {
        public override Task<IReadOnlyList<DebugBreakpoint>> StartAsync(
            DebugLaunchOptions options,
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken) =>
            Task.FromException<IReadOnlyList<DebugBreakpoint>>(
                new DebugSessionException("未找到 netcoredbg 调试适配器（测试模拟）"));
    }

    /// <summary>第一次断点下发卡住不返回，用来观察第二次是否排队。</summary>
    private sealed class GatedDebugSession : FakeDebugSession
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int CallCount { get; private set; }

        public Task FirstStarted => _firstStarted.Task;

        public void Release() => _release.TrySetResult();

        public override async Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken)
        {
            CallCount++;
            _firstStarted.TrySetResult();
            await _release.Task.ConfigureAwait(false);
            return await base.SetBreakpointsAsync(breakpoints, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>第一次下发抛非预期异常，用来验证串行链不会被一次失败永久污染。</summary>
    private sealed class FlakyDebugSession : FakeDebugSession
    {
        public int CallCount { get; private set; }

        public override Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return CallCount == 1
                ? Task.FromException<IReadOnlyList<DebugBreakpoint>>(new InvalidOperationException("模拟下发失败"))
                : base.SetBreakpointsAsync(breakpoints, cancellationToken);
        }
    }

    private class FakeDebugSession : IDebugSession
    {
        private IReadOnlyList<DebugStackFrame> _frames = [];

        public int StopCount { get; private set; }

        public int DisposeCount { get; private set; }

        public IReadOnlyList<BreakpointSpec> StartedWith { get; private set; } = [];

        public DebugLaunchOptions? LastOptions { get; private set; }

        public IReadOnlyList<BreakpointSpec> LastSetBreakpoints { get; private set; } = [];

        /// <summary>监视求值记录：表达式 + 当时的帧号，用于断言「按当前帧求值」。</summary>
        public List<(string Expression, int? FrameId)> Evaluations { get; } = [];

        public DebugState State { get; private set; } = DebugState.Idle;

        public int? CurrentThreadId { get; private set; }

        public int? CurrentLine { get; private set; }

        /// <summary>适配器声明的能力；默认 None，等价于真实 netcoredbg（不支持设置下一语句）。</summary>
        public DebugSessionCapabilities Capabilities { get; set; } = DebugSessionCapabilities.None;

        /// <summary>「设置下一语句」收到的行号，按顺序记录（命令被置灰时应当为空）。</summary>
        public List<int> SetNextStatementLines { get; } = [];

        public event EventHandler<DebugStateChangedEventArgs>? StateChanged;

        public event EventHandler<DebugStoppedEventArgs>? Stopped;

        public event EventHandler<IReadOnlyList<DebugBreakpoint>>? BreakpointsChanged;

        public event EventHandler<DebugOutputEventArgs>? Output;

        public event EventHandler? Terminated;

        public virtual Task<IReadOnlyList<DebugBreakpoint>> StartAsync(
            DebugLaunchOptions options,
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken)
        {
            StartedWith = breakpoints;
            LastOptions = options;
            State = DebugState.Running;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            return Task.FromResult(Verify(breakpoints));
        }

        public void StopAt(int line, params DebugStackFrame[] frames)
        {
            _frames = frames;
            CurrentLine = line;
            CurrentThreadId = 1;
            State = DebugState.Paused;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            Stopped?.Invoke(this, new DebugStoppedEventArgs("breakpoint", 1, true));
        }

        /// <summary>模拟「因异常停下」：reason 固定 exception，description 可空以覆盖两条提示分支。</summary>
        public void StopAtException(int line, string? description = null, params DebugStackFrame[] frames)
        {
            _frames = frames;
            CurrentLine = line;
            CurrentThreadId = 1;
            State = DebugState.Paused;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            Stopped?.Invoke(this, new DebugStoppedEventArgs("exception", 1, true, description));
        }

        public void RaiseOutput(string category, string text) =>
            Output?.Invoke(this, new DebugOutputEventArgs(category, text));

        public virtual Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
            IReadOnlyList<BreakpointSpec> breakpoints,
            CancellationToken cancellationToken)
        {
            LastSetBreakpoints = breakpoints;
            var verified = Verify(breakpoints);
            BreakpointsChanged?.Invoke(this, verified);
            return Task.FromResult(verified);
        }

        public Task ContinueAsync(CancellationToken cancellationToken)
        {
            CurrentLine = null;
            State = DebugState.Running;
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(State));
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StepOverAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StepIntoAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StepOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <summary>「运行到光标」的记录：会话层是临时断点实现，控制器只负责把行号递下去。</summary>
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

        public Task<DebugSetNextStatementResult> SetNextStatementAsync(
            int line,
            CancellationToken cancellationToken)
        {
            SetNextStatementLines.Add(line);
            return Task.FromResult(Capabilities.SupportsSetNextStatement
                ? DebugSetNextStatementResult.Success
                : DebugSetNextStatementResult.Unsupported(DebugMessages.SetNextStatementUnsupported));
        }

        public Task<IReadOnlyList<DebugStackFrame>> GetStackFramesAsync(
            int? threadId,
            CancellationToken cancellationToken) => Task.FromResult(_frames);

        public Task<IReadOnlyList<DebugScope>> GetScopesAsync(int frameId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugScope>>([new DebugScope(100, "局部变量", Expensive: false)]);

        public Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(
            int variablesReference,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugVariable>>([new DebugVariable("x", "1", "int", 0)]);

        public Task<DebugEvaluation> EvaluateAsync(
            string expression,
            int? frameId,
            CancellationToken cancellationToken)
        {
            Evaluations.Add((expression, frameId));

            // 以 error: 开头的表达式模拟适配器失败，用来验收错误文本路径。
            return Task.FromResult(expression.StartsWith("error:", StringComparison.Ordinal)
                ? new DebugEvaluation(expression, "未找到当前上下文的名称", null, IsError: true)
                : new DebugEvaluation(expression, $"值({expression})", "int", IsError: false));
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            StopCount++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            Terminated?.Invoke(this, EventArgs.Empty);
            return ValueTask.CompletedTask;
        }

        private static IReadOnlyList<DebugBreakpoint> Verify(IReadOnlyList<BreakpointSpec> breakpoints) =>
            breakpoints
                .Select(spec => new DebugBreakpoint(spec.Line, 1, Verified: true, Message: null))
                .ToArray();
    }
}