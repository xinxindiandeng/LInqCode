using System.IO;
using System.Threading.Channels;
using LinqCode.Abstractions.Debugging;
using LinqCode.Debugger.Dap;
using Xunit;

namespace LinqCode.Debugger.Tests;

public sealed class DapDebugSessionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static string SourcePath =>
        Path.Combine(Path.GetTempPath(), "LinqCode.Debug.Tests", "query.linq");

    private static DebugLaunchOptions Options(string sourcePath) => new()
    {
        ProgramPath = Path.Combine(Path.GetTempPath(), "LinqCode.Host.dll"),
        ProgramArguments = ["--debug-run", "request.json"],
        WorkingDirectory = Path.GetTempPath(),
        SourcePath = sourcePath,
        TimeoutMs = 5000,
    };

    [Fact]
    public async Task StartStopsAtBreakpointAndMapsSourceLine()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);

        var stopped = await recorder.NextAsync().WaitAsync(Timeout);

        Assert.Equal(DebugState.Paused, session.State);
        Assert.Equal(3, session.CurrentLine);
        Assert.Equal(1, session.CurrentThreadId);
        Assert.Equal("breakpoint", stopped.Reason);
        Assert.Equal(1, stopped.ThreadId);

        var source = adapter.LastSetBreakpointsArguments!["source"]!;
        Assert.Equal(Path.GetFileName(SourcePath), (string?)source["name"]);
        Assert.Equal(SourcePath, (string?)source["path"]);
        var lines = adapter.LastSetBreakpointsArguments["breakpoints"]!.AsArray();
        Assert.Equal(3, (int)lines[0]!["line"]!);
    }

    [Fact]
    public async Task AdapterHandshakeFailureCarriesActionableHint()
    {
        // 真实 netcoredbg 握手失败时，DAP 只回一句 "Failed command 'configurationDone' : 0x80004005"。
        // 用户拿到十六进制号无从下手，所以启动失败必须自带下一步。
        var adapter = new FakeDapAdapter(SourcePath, 3)
        {
            ConfigurationDoneFailure = "Failed command 'configurationDone' : 0x80004005",
        };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        var error = await Assert.ThrowsAsync<DebugSessionException>(
            () => session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
                .WaitAsync(Timeout));

        Assert.Contains("0x80004005", error.Message);
        Assert.Contains(DebugMessages.AdapterStartFailedHint, error.Message);
        // 启动失败会走 StopCoreAsync，会话收尾成 Terminated 而不是留在 Starting。
        Assert.Equal(DebugState.Terminated, session.State);
    }

    [Fact]
    public async Task ProtocolFailureWithoutAdapterCodeIsNotDressedUpAsHandshakeFailure()
    {
        // 提示只挂在 E_FAIL 上：其它协议错误保持原文，避免每条报错都拖一段无关长文。
        var adapter = new FakeDapAdapter(SourcePath, 3)
        {
            ConfigurationDoneFailure = "Failed command 'configurationDone' : malformed request",
        };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        var error = await Assert.ThrowsAsync<DebugSessionException>(
            () => session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
                .WaitAsync(Timeout));

        Assert.Contains("malformed request", error.Message);
        Assert.DoesNotContain(DebugMessages.AdapterStartFailedHint, error.Message);
    }

    [Fact]
    public async Task StepOverAdvancesExecutionLine()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);
        Assert.Equal(3, session.CurrentLine);

        await session.StepOverAsync(CancellationToken.None).WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        Assert.Equal(DebugState.Paused, session.State);
        Assert.Equal(4, session.CurrentLine);
    }

    [Fact]
    public async Task LocalsExposeExpandableCollectionElements()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        var frames = await session.GetStackFramesAsync(null, CancellationToken.None).WaitAsync(Timeout);
        var frame = Assert.Single(frames);
        Assert.Equal(SourcePath, frame.FilePath);

        var scopes = await session.GetScopesAsync(frame.Id, CancellationToken.None).WaitAsync(Timeout);
        var locals = Assert.Single(scopes);
        Assert.Equal("Locals", locals.Name);

        var variables = await session.GetVariablesAsync(locals.VariablesReference, CancellationToken.None)
            .WaitAsync(Timeout);
        var collection = Assert.Single(variables, variable => variable.Name == "numbers");
        Assert.True(collection.VariablesReference > 0);

        var elements = await session.GetVariablesAsync(collection.VariablesReference, CancellationToken.None)
            .WaitAsync(Timeout);
        Assert.Equal(3, elements.Count);
        Assert.Equal(new[] { "[0]", "[1]", "[2]" }, elements.Select(element => element.Name));
    }

    [Fact]
    public async Task StopDisconnectsAndTerminatesAdapter()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        await session.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        Assert.True(adapter.DisconnectReceived);
        Assert.True(adapter.HasExited);
        Assert.Equal(DebugState.Terminated, session.State);
        Assert.Contains("disconnect", adapter.Commands);
    }

    [Fact]
    public async Task BreakpointsAreReplacedWhenUpdated()
    {
        var adapter = new FakeDapAdapter(SourcePath, 2);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(2)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        var verified = await session.SetBreakpointsAsync([new BreakpointSpec(7)], CancellationToken.None)
            .WaitAsync(Timeout);

        var breakpoint = Assert.Single(verified);
        Assert.Equal(7, breakpoint.Line);
        Assert.True(breakpoint.Verified);
        var lines = adapter.LastSetBreakpointsArguments!["breakpoints"]!.AsArray();
        Assert.Equal(7, (int)lines[0]!["line"]!);
    }

    [Fact]
    public async Task StartHidesInternalEntryBreakpointFromUi()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        var options = new DebugLaunchOptions
        {
            ProgramPath = Path.Combine(Path.GetTempPath(), "LinqCode.Host.dll"),
            ProgramArguments = ["--debug-run", "request.json"],
            WorkingDirectory = Path.GetTempPath(),
            SourcePath = SourcePath,
            TimeoutMs = 5000,
            RunToLine = 3,
        };
        var verified = await session.StartAsync(options, [], CancellationToken.None).WaitAsync(Timeout);

        // 用户没有下断点：入口断点只发给适配器，不能出现在 UI 返回结果里。
        Assert.Empty(verified);
        var lines = adapter.SetBreakpointRequests[0]!["breakpoints"]!.AsArray();
        Assert.Equal(3, (int)lines[0]!["line"]!);
    }

    [Fact]
    public async Task RunToLineArmsTemporaryBreakpointAndClearsItAfterStop()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);
        Assert.Equal(3, session.CurrentLine);

        // 适配器继续后停在 7：临时断点必须让执行行跟到 7。
        adapter.StopOnContinueLine = 7;
        await session.RunToLineAsync(7, CancellationToken.None).WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        Assert.Equal(DebugState.Paused, session.State);
        Assert.Equal(7, session.CurrentLine);

        // 下发时必须带上临时断点（3 是用户断点，7 是临时的）。
        // 这里只能查「记录里出现过一次 [3, 7]」，不能取 [^1]：撤临时断点是另一条异步链，
        // 它和「停下事件被这条测试看到」谁先落地取决于调度——单跑本用例时撤断点几乎必然先到，
        // 那样 [^1] 只剩 [3]，断言会误报（实测单跑 3/3 失败、整工程跑通过，产品行为本身没变）。
        var armed = false;
        for (var index = 0; index < adapter.SetBreakpointRequests.Count && !armed; index++)
        {
            var lines = adapter.SetBreakpointRequests[index]!["breakpoints"]!.AsArray()
                .Select(item => (int)item!["line"]!)
                .ToArray();
            armed = lines.SequenceEqual([3, 7]);
        }

        Assert.True(armed, "临时断点没有随 setBreakpoints 下发。");

        // 停下后临时断点要撤掉：最终一次下发只剩用户断点，否则循环里会反复命中。
        var cleared = false;
        for (var attempt = 0; attempt < 100 && !cleared; attempt++)
        {
            await Task.Delay(20);
            if (adapter.SetBreakpointRequests.Count < 3)
            {
                continue;
            }

            var last = adapter.SetBreakpointRequests[^1]!["breakpoints"]!.AsArray();
            cleared = last.Count == 1 && (int)last[0]!["line"]! == 3;
        }

        Assert.True(cleared, "临时断点在停下后没有被撤销。");
    }

    [Fact]
    public async Task RunToLineReusesUserBreakpointOnSameLine()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);
        var before = adapter.SetBreakpointRequests.Count;

        // 光标行本来就是用户断点：只需 continue，不能再插一个临时断点
        // （插了以后撤销会把用户断点一起抹掉）。
        adapter.StopOnContinueLine = 3;
        await session.RunToLineAsync(3, CancellationToken.None).WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        Assert.Equal(3, session.CurrentLine);
        Assert.Equal(before, adapter.SetBreakpointRequests.Count);
    }

    [Fact]
    public async Task RunToLineWithoutSessionReportsNotStarted()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        var exception = await Assert.ThrowsAsync<DebugSessionException>(
            () => session.RunToLineAsync(7, CancellationToken.None));
        Assert.Equal(DebugErrorCodes.NotStarted, exception.Code);
    }

    [Fact]
    public async Task ExceptionBreakpointsOnlySendConfiguredFilters()
    {
        // 两个开关都打开：过滤器顺序固定为「首次机会在前」，避免每次下发顺序漂移。
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        await session.StartAsync(ExceptionOptions(BreakOnThrow: true, BreakOnUnhandled: true), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);

        var filters = adapter.ExceptionBreakpointRequests[0]!.AsArray();
        Assert.Equal(new[] { "all", "user-unhandled" }, filters.Select(item => (string?)item));
    }

    [Fact]
    public async Task ExceptionBreakpointsDefaultToEmptyFilters()
    {
        // 默认全关：下发的必须是空数组，而不是干脆不发——netcoredbg 会沿用上一次的异常断点集合。
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);

        Assert.Empty(adapter.ExceptionBreakpointRequests[0]!.AsArray());
    }

    [Fact]
    public async Task SetExceptionBreakpointsUpdatesAdapterAtRuntime()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        // 暂停中只补开「未处理」：适配器侧应当是覆盖而不是追加。
        await session.SetExceptionBreakpointsAsync(new DebugExceptionOptions(BreakOnUnhandled: true), CancellationToken.None)
            .WaitAsync(Timeout);

        var filters = adapter.ExceptionBreakpointRequests[^1]!.AsArray();
        Assert.Equal(new[] { "user-unhandled" }, filters.Select(item => (string?)item));
    }

    [Fact]
    public async Task ExceptionStopCarriesAdapterDescription()
    {
        // netcoredbg 的 stopped 事件不带 description，异常类型与消息要再问一次 exceptionInfo。
        var adapter = new FakeDapAdapter(SourcePath, 3)
        {
            StopOnContinueLine = 3,
            StopOnContinueIsException = true,
            ExceptionId = "System.DivideByZeroException",
            ExceptionDescription = "Attempted to divide by zero.",
        };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(
                ExceptionOptions(BreakOnThrow: true),
                [new BreakpointSpec(3)],
                CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        await session.ContinueAsync(CancellationToken.None).WaitAsync(Timeout);
        var stopped = await recorder.NextAsync().WaitAsync(Timeout);

        Assert.True(stopped.IsException);
        Assert.Equal(DebugStopReasons.Exception, stopped.Reason);
        Assert.Equal(
            "System.DivideByZeroException: Attempted to divide by zero.",
            stopped.Description);
        Assert.Contains("exceptionInfo", adapter.Commands);
    }

    [Fact]
    public async Task ExceptionStopSurvivesMissingExceptionInfo()
    {
        // 适配器回 0x80004005（例如异常已被丢弃）时只能少一句说明，不能把暂停变成错误。
        var adapter = new FakeDapAdapter(SourcePath, 3)
        {
            StopOnContinueLine = 3,
            StopOnContinueIsException = true,
        };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        await session.ContinueAsync(CancellationToken.None).WaitAsync(Timeout);
        var stopped = await recorder.NextAsync().WaitAsync(Timeout);

        Assert.True(stopped.IsException);
        Assert.Null(stopped.Description);
        Assert.Equal(DebugState.Paused, session.State);
        Assert.Equal(3, session.CurrentLine);
    }

    [Fact]
    public async Task ExceptionDescriptionPrefersExceptionInfoOverStoppedText()
    {
        // 真实适配器的 stopped.text 是 "Exception thrown: 'X' in LpQuery_xxx.exe"：
        // 有类型没消息，还带用户看不懂的临时程序集名。exceptionInfo 才是可读的答案。
        var adapter = new FakeDapAdapter(SourcePath, 3)
        {
            StopOnContinueLine = 3,
            StopOnContinueIsException = true,
            StopText = "Exception thrown: 'System.DivideByZeroException' in LpQuery_deadbeef.exe",
            ExceptionId = "System.DivideByZeroException",
            ExceptionDescription = "Attempted to divide by zero.",
        };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        await session.ContinueAsync(CancellationToken.None).WaitAsync(Timeout);
        var stopped = await recorder.NextAsync().WaitAsync(Timeout);

        Assert.Equal(
            "System.DivideByZeroException: Attempted to divide by zero.",
            stopped.Description);
    }

    [Fact]
    public async Task ExceptionDescriptionFallsBackToStoppedText()
    {
        // exceptionInfo 失败时退回 stopped.text：信息弱一些（没有异常消息），但至少还有类型。
        var adapter = new FakeDapAdapter(SourcePath, 3)
        {
            StopOnContinueLine = 3,
            StopOnContinueIsException = true,
            StopText = "Exception thrown: 'System.InvalidOperationException' in LpQuery_deadbeef.exe",
        };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        await session.ContinueAsync(CancellationToken.None).WaitAsync(Timeout);
        var stopped = await recorder.NextAsync().WaitAsync(Timeout);

        Assert.Equal(
            "Exception thrown: 'System.InvalidOperationException' in LpQuery_deadbeef.exe",
            stopped.Description);
    }

    [Fact]
    public async Task CapabilitiesAreEmptyWhenAdapterDoesNotDeclareGotoTargets()
    {
        // 真实 netcoredbg 的 initialize 响应里没有 supportsGotoTargetsRequest：
        // 缺省即「不支持」，界面据此把「设置下一语句」置灰。
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        Assert.False(session.Capabilities.SupportsSetNextStatement);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);

        Assert.False(session.Capabilities.SupportsSetNextStatement);
    }

    [Fact]
    public async Task CapabilitiesFollowDeclaredGotoTargets()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3) { SupportsGotoTargets = true };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);

        Assert.True(session.Capabilities.SupportsSetNextStatement);
    }

    [Fact]
    public async Task SetNextStatementIsRejectedWithoutSendingRequests()
    {
        // 不支持时连请求都不发：发过去只会换回一行 0x80004001，
        // 既浪费一次往返，也会把「适配器没这功能」伪装成运行时错误。
        var adapter = new FakeDapAdapter(SourcePath, 3);
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        var result = await session.SetNextStatementAsync(5, CancellationToken.None).WaitAsync(Timeout);

        Assert.False(result.Moved);
        Assert.Equal(DebugMessages.SetNextStatementUnsupported, result.Reason);
        Assert.DoesNotContain("gotoTargets", adapter.Commands);
        Assert.DoesNotContain("goto", adapter.Commands);
        // 会话仍在暂停态：一次不支持的操作不能把调试状态带跑。
        Assert.Equal(DebugState.Paused, session.State);
    }

    [Fact]
    public async Task SetNextStatementMovesToTargetLine()
    {
        var adapter = new FakeDapAdapter(SourcePath, 3)
        {
            SupportsGotoTargets = true,
            GotoTargetLine = 7,
        };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        var result = await session.SetNextStatementAsync(7, CancellationToken.None).WaitAsync(Timeout);

        Assert.True(result.Moved);
        Assert.Null(result.Reason);

        var targets = adapter.LastGotoTargetsArguments!;
        Assert.Equal(7, (int)targets["line"]!);
        Assert.Equal(SourcePath, (string?)targets["source"]!["path"]);

        var jumped = adapter.LastGotoArguments!;
        Assert.Equal(1, (int)jumped["threadId"]!);
        Assert.Equal(7, (int)jumped["targetId"]!);

        // 适配器按 DAP 语义在跳转后补发 stopped（reason = goto），执行行随之上报。
        var stopped = await recorder.NextAsync().WaitAsync(Timeout);
        Assert.Equal(DebugStopReasons.Goto, stopped.Reason);
        Assert.Equal(7, session.CurrentLine);
    }

    [Fact]
    public async Task SetNextStatementReturnsUnsupportedWhenAdapterRefuses()
    {
        // 声明了能力却仍然回 E_NOTIMPL 的适配器真实存在：这条路径必须折叠成「不支持」而不是异常。
        var adapter = new FakeDapAdapter(SourcePath, 3) { SupportsGotoTargets = true };
        adapter.Start();
        await using var session = new DapDebugSession(_ => adapter);
        using var recorder = new StopRecorder(session);

        await session.StartAsync(Options(SourcePath), [new BreakpointSpec(3)], CancellationToken.None)
            .WaitAsync(Timeout);
        await recorder.NextAsync().WaitAsync(Timeout);

        var result = await session.SetNextStatementAsync(5, CancellationToken.None).WaitAsync(Timeout);

        Assert.False(result.Moved);
        Assert.Contains("0x80004001", result.Reason);
        // gotoTargets 已经发出去并失败，goto 不该再跟着发（按精确名比较，避免和 gotoTargets 混淆）。
        Assert.Equal(0, adapter.Commands.Count(command => string.Equals(command, "goto", StringComparison.Ordinal)));
        Assert.Equal(DebugState.Paused, session.State);
    }

    private static DebugLaunchOptions ExceptionOptions(bool BreakOnThrow = false, bool BreakOnUnhandled = false) =>        Options(SourcePath) with
        {
            ExceptionBreakpoints = new DebugExceptionOptions(BreakOnThrow, BreakOnUnhandled),
        };

    private sealed class StopRecorder : IDisposable
    {
        private readonly Channel<DebugStoppedEventArgs> _stops = Channel.CreateUnbounded<DebugStoppedEventArgs>();

        public StopRecorder(IDebugSession session) =>
            session.Stopped += (_, args) => _stops.Writer.TryWrite(args);

        public Task<DebugStoppedEventArgs> NextAsync() => _stops.Reader.ReadAsync().AsTask();

        public void Dispose() => _stops.Writer.TryComplete();
    }
}
