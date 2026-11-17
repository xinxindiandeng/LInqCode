using Lp.Abstractions.Debugging;
using Lp.Arc.Services.Debugging;
using Lp.Arc.Services.Documents;
using Xunit;

namespace Lp.Arc.Tests;

/// <summary>
/// 调试面板模型：会话事件如何落到断点、执行行、调用栈与文档状态上。
/// </summary>
/// <remarks>
/// 用假会话替代 netcoredbg：这里验的是「服务层的编排」，适配器协议由 Lp.Debugger.Tests 覆盖。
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
    public async Task MissingFactoryReportsAdapterNotFound()
    {
        var document = Create(factory: null);

        await document.StartDebugAsync();

        Assert.False(document.IsDebugging);
        Assert.Equal("调试不可用", document.StatusText);
        Assert.True(document.HasError);
        var error = Assert.IsType<Lp.Arc.Services.Results.ErrorResult>(Assert.Single(document.Results));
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

        public IReadOnlyList<BreakpointSpec> LastSetBreakpoints { get; private set; } = [];

        public DebugState State { get; private set; } = DebugState.Idle;

        public int? CurrentThreadId { get; private set; }

        public int? CurrentLine { get; private set; }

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

        public Task<IReadOnlyList<DebugStackFrame>> GetStackFramesAsync(
            int? threadId,
            CancellationToken cancellationToken) => Task.FromResult(_frames);

        public Task<IReadOnlyList<DebugScope>> GetScopesAsync(int frameId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugScope>>([new DebugScope(100, "局部变量", Expensive: false)]);

        public Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(
            int variablesReference,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DebugVariable>>([new DebugVariable("x", "1", "int", 0)]);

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