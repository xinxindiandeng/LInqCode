using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Controls;
using LINQPad;
using LINQPad.Controls;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 反向通道：脚本发命令 → 结果区执行 → 结果回到脚本。
/// </summary>
/// <remarks>
/// 这里用假的结果区验证「命令的形状」与「失败语义」，不验证真实 DOM ——
/// 真 DOM 那一段只有 WebView 能跑，由 <c>--shot</c> 门禁与手工验收入口脚本覆盖。
/// </remarks>
public sealed class ControlCommandTests
{
    /// <summary>记录收到的命令，并按预设返回结果的假结果区。</summary>
    private sealed class FakeHost : IControlCommandHost
    {
        private readonly Func<ControlCommand, ControlCommandResult>? _respond;

        public FakeHost(Func<ControlCommand, ControlCommandResult>? respond = null) => _respond = respond;

        public List<(string QueryId, ControlCommand Command)> Received { get; } = [];

        public Task<ControlCommandResult> RunCommandAsync(
            string queryId,
            ControlCommand command,
            CancellationToken cancellationToken)
        {
            Received.Add((queryId, command));
            return Task.FromResult(_respond?.Invoke(command) ?? ControlCommandResult.Done());
        }
    }

    /// <summary>建一个「正在查询中」的环境：有 queryId、有可注销的登记。</summary>
    private static IDisposable Session(string queryId, IControlCommandHost? host)
    {
        var dispatcher = new ScriptDispatcher(queryId);
        ScriptSessions.Register(dispatcher);
        ScriptSessions.AttachHost(queryId, host);
        var scope = dispatcher.Use();
        return new Cleanup(scope, dispatcher, queryId);
    }

    [Fact]
    public void FocusSendsTheRenderedId()
    {
        var host = new FakeHost();
        using var session = Session("q-focus", host);
        var button = new Button("点我");
        button.ToHtml();

        button.Focus();

        var (queryId, command) = Assert.Single(host.Received);
        Assert.Equal("q-focus", queryId);
        Assert.Equal(ControlCommandKind.Focus, command.Kind);
        Assert.Equal(button.HtmlElement.ID, command.ControlId);
    }

    [Fact]
    public void FocusWithoutAHostIsSilent()
    {
        using var session = Session("q-focus-none", host: null);
        var button = new Button("点我");
        button.ToHtml();

        // 没有结果区接管时聚焦失败是「什么也没发生」，不该让整段脚本崩。
        button.Focus();
    }

    [Fact]
    public void FocusBeforeRenderExplainsWhyItCannotWork()
    {
        using var session = Session("q-focus-early", new FakeHost());
        var button = new Button("点我");

        var error = Assert.Throws<InvalidOperationException>(button.Focus);

        Assert.Contains("渲染", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EvalReturnsWhatTheHostComputed()
    {
        var host = new FakeHost(_ => ControlCommandResult.WithValue("abc"));
        using var session = Session("q-eval", host);
        var button = new Button("点我");
        button.ToHtml();

        var value = button.HtmlElement.Eval("el.innerText");

        Assert.Equal("abc", value);
        Assert.Equal("el.innerText", Assert.Single(host.Received).Command.Code);
    }

    [Fact]
    public void EvalWithoutAHostFailsLoudly()
    {
        using var session = Session("q-eval-none", host: null);
        var button = new Button("点我");
        button.ToHtml();

        // 要返回值的成员不能静默给 null：脚本会把「空」当成求值结果用下去。
        Assert.Throws<NotSupportedException>(() => button.HtmlElement.Eval("1"));
    }

    [Fact]
    public void EvalCarriesTheHostsFailureReason()
    {
        var host = new FakeHost(_ => ControlCommandResult.Failed("页面上找不到元素"));
        using var session = Session("q-eval-fail", host);
        var button = new Button("点我");
        button.ToHtml();

        var error = Assert.Throws<NotSupportedException>(() => button.HtmlElement.Eval("1"));

        Assert.Contains("页面上找不到元素", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvalAsyncGoesThroughTheSameChannel()
    {
        var host = new FakeHost(_ => ControlCommandResult.WithValue("42"));
        using var session = Session("q-eval-async", host);
        var button = new Button("点我");
        button.ToHtml();

        var value = await button.HtmlElement.EvalAsync("6*7");

        Assert.Equal("42", value);
    }

    [Fact]
    public void ArgumentsAreEncodedAsJsonLiterals()
    {
        var host = new FakeHost(_ => ControlCommandResult.WithValue("ok"));
        using var session = Session("q-args", host);
        var button = new Button("点我");
        button.ToHtml();

        button.HtmlElement.InvokeMethod("setData", "中文", 3, true);

        var command = Assert.Single(host.Received).Command;
        Assert.Equal(ControlCommandKind.InvokeMethod, command.Kind);
        Assert.Equal("setData", command.Method);
        Assert.NotNull(command.Args);

        // 每个参数都是独立的 JSON 字面量：字符串带引号、数字与布尔原样。
        Assert.Equal("\"中文\"", command.Args![0]);
        Assert.Equal("3", command.Args[1]);
        Assert.Equal("true", command.Args[2]);
    }

    [Fact]
    public void WindowScopedCallsHaveNoElementId()
    {
        var host = new FakeHost(_ => ControlCommandResult.WithValue("ok"));
        using var session = Session("q-window", host);
        var button = new Button("点我");
        button.ToHtml();

        button.HtmlElement.EvalMethodOnWindow("lpDebugDump");

        var command = Assert.Single(host.Received).Command;
        Assert.Null(command.ControlId);
        Assert.Equal("lpDebugDump", command.Method);
    }

    [Fact]
    public void RunDoesNotWaitForAValue()
    {
        var host = new FakeHost(_ => ControlCommandResult.Failed("不该被阻塞"));
        using var session = Session("q-run", host);
        var button = new Button("点我");
        button.ToHtml();

        // Run 不需要返回值：结果区拒绝执行也不该抛到脚本里。
        button.HtmlElement.Run("el.style.color = 'red'");

        var command = Assert.Single(host.Received).Command;
        Assert.Equal(ControlCommandKind.Run, command.Kind);
        Assert.False(command.NeedResponse);
    }

    [Fact]
    public void SelectAllGoesToTheTextBoxThatWasRendered()
    {
        var host = new FakeHost();
        using var session = Session("q-select", host);
        var box = new TextBox("初始文本");
        box.ToHtml();

        box.SelectAll();

        var command = Assert.Single(host.Received).Command;
        Assert.Equal(ControlCommandKind.SelectAll, command.Kind);
        Assert.Equal(box.HtmlElement.ID, command.ControlId);
    }

    [Fact]
    public void SelectAllBeforeRenderExplainsWhyItCannotWork()
    {
        using var session = Session("q-select-early", new FakeHost());
        var area = new TextArea();

        Assert.Throws<InvalidOperationException>(area.SelectAll);
    }

    [Fact]
    public void ClearResultsIsAddressedToTheWholeResultArea()
    {
        var host = new FakeHost();
        using var session = Session("q-clear", host);

        Util.ClearResults();

        var command = Assert.Single(host.Received).Command;
        Assert.Equal(ControlCommandKind.ClearResults, command.Kind);
        Assert.Null(command.ControlId);
    }

    [Fact]
    public async Task UnknownQueryGetsNoResponse()
    {
        // 没登记过这个查询：命令必须明确失败，而不是发到某个「默认结果区」上。
        var result = await ScriptSessions.RunCommandAsync(
            "q-missing",
            new ControlCommand(ControlCommandKind.Focus, "lpctl-1"),
            CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("没有结果区", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnregisteringTheHostStopsCommands()
    {
        var host = new FakeHost();
        var dispatcher = new ScriptDispatcher("q-detach");
        ScriptSessions.Register(dispatcher);
        ScriptSessions.AttachHost("q-detach", host);
        ScriptSessions.AttachHost("q-detach", null);
        using var scope = dispatcher.Use();

        var result = await ScriptSessions.RunCommandAsync(
            "q-detach",
            new ControlCommand(ControlCommandKind.Focus, "lpctl-1"),
            CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Empty(host.Received);
        ScriptSessions.Unregister("q-detach");
    }

    [Fact]
    public void WaitGivesUpInsteadOfHangingForever()
    {
        var previous = ControlInterop.Timeout;
        ControlInterop.Timeout = TimeSpan.FromMilliseconds(80);
        try
        {
            using var session = Session("q-timeout", new PendingHost());
            var button = new Button("点我");
            button.ToHtml();

            // 结果区不回应时脚本必须拿到失败，而不是永久挂住（界面上表现为「查询卡死」）。
            var error = Assert.Throws<TimeoutException>(() => button.HtmlElement.Eval("1"));

            Assert.Contains("没有收到结果区", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            ControlInterop.Timeout = previous;
        }
    }

    /// <summary>收下命令但永不回应，用来验证等待上限。</summary>
    private sealed class PendingHost : IControlCommandHost
    {
        private readonly TaskCompletionSource<ControlCommandResult> _never = new();

        public Task<ControlCommandResult> RunCommandAsync(
            string queryId,
            ControlCommand command,
            CancellationToken cancellationToken) => _never.Task;
    }

    /// <summary>测试收尾：把静态注册表还原，避免用例之间互相看得见对方的宿主。</summary>
    private sealed class Cleanup(IDisposable scope, ScriptDispatcher dispatcher, string queryId) : IDisposable
    {
        public void Dispose()
        {
            scope.Dispose();
            ScriptSessions.AttachHost(queryId, null);
            ScriptSessions.Unregister(queryId);
            dispatcher.Dispose();
        }
    }
}
