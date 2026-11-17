using System.IO;
using System.Threading.Channels;
using Lp.Abstractions.Debugging;
using Lp.Debugger.Dap;
using Xunit;

namespace Lp.Debugger.Tests;

public sealed class DapDebugSessionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static string SourcePath =>
        Path.Combine(Path.GetTempPath(), "Lp.Debug.Tests", "query.linq");

    private static DebugLaunchOptions Options(string sourcePath) => new()
    {
        ProgramPath = Path.Combine(Path.GetTempPath(), "Lp.Host.dll"),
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
            ProgramPath = Path.Combine(Path.GetTempPath(), "Lp.Host.dll"),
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

    private sealed class StopRecorder : IDisposable
    {
        private readonly Channel<DebugStoppedEventArgs> _stops = Channel.CreateUnbounded<DebugStoppedEventArgs>();

        public StopRecorder(IDebugSession session) =>
            session.Stopped += (_, args) => _stops.Writer.TryWrite(args);

        public Task<DebugStoppedEventArgs> NextAsync() => _stops.Reader.ReadAsync().AsTask();

        public void Dispose() => _stops.Writer.TryComplete();
    }
}
