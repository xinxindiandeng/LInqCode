using System.Globalization;
using Lp.Abstractions.Debugging;
using Lp.Core.Queries;
using Lp.Localization;
using Lp.UI.Debugging;
using Lp.UI.Shell;
using Xunit;

namespace Lp.UI.Tests;

public sealed class DebuggerViewModelTests
{
    private static readonly ILocalizer Local = Lp.Localization.Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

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

    private static QueryTabViewModel CreateTab(string code = "var numbers = new List<int> { 1, 2, 3 };") =>
        new(
            new QueryDocument(new QueryHeader(), code, hadHeader: false),
            filePath: null,
            Local);

    private static DebugLaunchOptions Options() => new()
    {
        ProgramPath = "Lp.Host.dll",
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
