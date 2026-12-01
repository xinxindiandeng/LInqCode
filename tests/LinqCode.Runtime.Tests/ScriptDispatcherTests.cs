using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Controls;
using LINQPad.Controls;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 脚本侧事件调度器：登记、投递、串行执行、保活判定。
/// </summary>
/// <remarks>
/// 这些用例全部不碰 UI：事件从哪儿来（WebView / RPC）不影响调度语义，
/// 所以调度器可以脱离宿主单独验 —— 那正是把它拆出来的理由。
/// </remarks>
public sealed class ScriptDispatcherTests
{
    [Fact]
    public void StaticControlsAreNotRegistered()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        dispatcher.Attach(new Div(new Span("纯文本")));

        Assert.Equal(0, dispatcher.AttachedCount);
        Assert.False(dispatcher.Post(new ControlEvent("lpctl-1", ControlEventKind.Click)));
    }

    [Fact]
    public void InteractiveControlGetsARenderedId()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var button = new Button("点我", _ => { });
        dispatcher.Attach(button);

        Assert.NotNull(button.HtmlElement.ID);
        Assert.Equal(1, dispatcher.AttachedCount);
        Assert.Equal(1, dispatcher.HandlerCount);
        Assert.True(dispatcher.WantsKeepAlive);
    }

    [Fact]
    public void PostRunsTheHandlerOnDrain()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var clicks = 0;
        var button = new Button("点我", _ => clicks++);
        dispatcher.Attach(button);

        Assert.True(dispatcher.Post(new ControlEvent(button.HtmlElement.ID!, ControlEventKind.Click)));
        Assert.Equal(0, clicks);   // 投递只排队，不在宿主线程上跑

        Assert.Equal(1, dispatcher.Drain());
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void PostForUnknownControlIsRejected()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        Assert.False(dispatcher.Post(new ControlEvent("lpctl-404", ControlEventKind.Click)));
    }

    [Fact]
    public void DetachStopsKeepingTheSessionAlive()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var button = new Button("点我", _ => { });
        dispatcher.Attach(button);
        Assert.True(dispatcher.WantsKeepAlive);

        dispatcher.Detach(button);

        // Util.ReadLine 就是这样收线的：文本框用一次就撤登记，脚本跑完能正常结束。
        Assert.False(dispatcher.WantsKeepAlive);
    }

    [Fact]
    public void ExplicitKeepRunningHoldsTheSessionWithoutAnyControl()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        Assert.False(dispatcher.WantsKeepAlive);

        dispatcher.RequestKeepAlive();
        Assert.True(dispatcher.WantsKeepAlive);

        dispatcher.RequestStop();
        Assert.False(dispatcher.WantsKeepAlive);
    }

    [Fact]
    public void StopWinsOverRemainingHandlers()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        dispatcher.Attach(new Button("点我", _ => { }));

        dispatcher.RequestStop();

        // 页面上还有一个绑了处理器的按钮，但用户已经按了停止 —— 不该被拉回来。
        Assert.False(dispatcher.WantsKeepAlive);
        Assert.True(dispatcher.IsStopRequested);
    }

    [Fact]
    public void HandlerExceptionIsReportedAndDoesNotStopLaterEvents()
    {
        var errors = new List<Exception>();
        using var dispatcher = new ScriptDispatcher("q1", errors.Add);
        var ran = 0;

        var bad = new Button("坏", _ => throw new InvalidOperationException("故意的"));
        var good = new Button("好", _ => ran++);
        dispatcher.Attach(bad);
        dispatcher.Attach(good);

        dispatcher.Post(new ControlEvent(bad.HtmlElement.ID!, ControlEventKind.Click));
        dispatcher.Post(new ControlEvent(good.HtmlElement.ID!, ControlEventKind.Click));
        dispatcher.Drain();

        Assert.Single(errors);
        Assert.Equal(1, ran);
    }

    [Fact]
    public void WaitAndRunReturnsFalseOnTimeout()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        Assert.False(dispatcher.WaitAndRun(TimeSpan.FromMilliseconds(30)));
    }

    [Fact]
    public void WaitAndRunExecutesQueuedWork()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var button = new Button("点我", _ => { });
        dispatcher.Attach(button);
        dispatcher.Post(new ControlEvent(button.HtmlElement.ID!, ControlEventKind.Click));

        Assert.True(dispatcher.WaitAndRun(TimeSpan.FromSeconds(2)));
        Assert.Equal(0, dispatcher.Drain());
    }

    [Fact]
    public void ReadyEventFlipsIsRendered()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var button = new Button("点我", _ => { });
        var readyRaised = false;
        button.Ready += (_, _) => readyRaised = true;
        dispatcher.Attach(button);

        Assert.False(button.IsReady);
        dispatcher.Post(new ControlEvent(button.HtmlElement.ID!, ControlEventKind.Ready));
        dispatcher.Drain();

        Assert.True(button.IsReady);
        Assert.True(readyRaised);
        Assert.True(dispatcher.IsRendered);
    }
}
