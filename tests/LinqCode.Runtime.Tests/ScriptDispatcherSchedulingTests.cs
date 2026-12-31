using System.Collections.Concurrent;
using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Controls;
using LINQPad.Controls;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 脚本线程的事件调度：串行、不重入、不丢事件、停止能醒、处理器异常隔离。
/// </summary>
/// <remarks>
/// 这些断言就是「线程调度」这一层的合同：处理器只在等待它的那条线程上跑、同一时刻最多一个在跑、
/// 没人等待时事件只排队不执行、处理器抛异常不带走后续事件。没有这些，脚本作者默认的
/// 「我的 handler 不会被两个线程同时跑」就是空话。
/// </remarks>
public sealed class ScriptDispatcherSchedulingTests
{
    [Fact]
    public void EventsRunSeriallyOnTheDrainingThread()
    {
        using var dispatcher = new ScriptDispatcher("q-serial");
        var box = new TextBox();
        var running = 0;
        var maxConcurrent = 0;
        var calls = 0;
        var threads = new ConcurrentDictionary<int, byte>();
        box.TextInput += (_, _) =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxConcurrent, now);
            threads[Environment.CurrentManagedThreadId] = 0;
            Thread.SpinWait(500);
            Interlocked.Increment(ref calls);
            Interlocked.Decrement(ref running);
        };
        dispatcher.Attach(box);
        var id = box.HtmlElement.ID!;

        Parallel.For(0, 200, index =>
            Assert.True(dispatcher.Post(new ControlEvent(id, ControlEventKind.TextInput, Text: $"v{index}"))));

        var drained = dispatcher.Drain();

        Assert.Equal(200, drained);
        Assert.Equal(200, calls);
        Assert.Equal(1, maxConcurrent);
        Assert.Equal(Environment.CurrentManagedThreadId, Assert.Single(threads.Keys));
    }

    [Fact]
    public void EventsAreQueuedUntilSomeoneDrains()
    {
        using var dispatcher = new ScriptDispatcher("q-buffer");
        var box = new TextBox();
        var calls = 0;
        box.TextInput += (_, _) => calls++;
        dispatcher.Attach(box);
        var id = box.HtmlElement.ID!;

        for (var index = 0; index < 3; index++)
        {
            Assert.True(dispatcher.Post(new ControlEvent(id, ControlEventKind.TextInput, Text: "x")));
        }

        // 没有等待者时事件只排队：脚本还没跑到保活循环，用户先点了按钮也不能丢。
        Assert.Equal(0, calls);
        Assert.Equal(3, dispatcher.Drain());
        Assert.Equal(3, calls);
    }

    [Fact]
    public void HandlerPostingAnotherEventDoesNotReenter()
    {
        using var dispatcher = new ScriptDispatcher("q-reentry");
        var box = new TextBox();
        var order = new List<string>();
        var depth = 0;
        var maxDepth = 0;
        box.TextInput += (_, _) =>
        {
            var now = Interlocked.Increment(ref depth);
            InterlockedMax(ref maxDepth, now);
            order.Add(box.Text ?? string.Empty);
            if (box.Text == "outer")
            {
                // 处理器里再投一条：必须等当前这条跑完才轮到它，不能嵌套。
                dispatcher.Post(new ControlEvent(box.HtmlElement.ID!, ControlEventKind.TextInput, Text: "inner"));
            }

            Interlocked.Decrement(ref depth);
        };
        dispatcher.Attach(box);

        Assert.True(dispatcher.Post(new ControlEvent(box.HtmlElement.ID!, ControlEventKind.TextInput, Text: "outer")));
        Assert.Equal(2, dispatcher.Drain());

        Assert.Equal(new[] { "outer", "inner" }, order);
        Assert.Equal(1, maxDepth);
    }

    [Fact]
    public void HandlerExceptionIsIsolatedAndQueueKeepsDraining()
    {
        var errors = new ConcurrentQueue<Exception>();
        using var dispatcher = new ScriptDispatcher("q-errors", errors.Enqueue);
        var button = new Button("点我");
        button.Click += (_, _) => throw new InvalidOperationException("处理器炸了");
        dispatcher.Attach(button);
        var box = new TextBox();
        var calls = 0;
        box.TextInput += (_, _) => calls++;
        dispatcher.Attach(box);

        Assert.True(dispatcher.Post(new ControlEvent(button.HtmlElement.ID!, ControlEventKind.Click)));
        Assert.True(dispatcher.Post(new ControlEvent(box.HtmlElement.ID!, ControlEventKind.TextInput, Text: "still-alive")));

        Assert.Equal(2, dispatcher.Drain());
        Assert.Single(errors);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task WaitAsyncExitsPromptlyOnStop()
    {
        using var dispatcher = new ScriptDispatcher("q-stop");
        var wait = dispatcher.WaitAsync(CancellationToken.None);

        dispatcher.RequestStop();

        var finished = await Task.WhenAny(wait, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(wait, finished);
        await wait;
        Assert.True(dispatcher.IsStopRequested);
    }

    [Fact]
    public void DisposedDispatcherIsInert()
    {
        var dispatcher = new ScriptDispatcher("q-dispose");
        dispatcher.Dispose();

        // 释放之后再来事件不能抛、也不能排进一个永远没人读的队列。
        Assert.False(dispatcher.WaitAndRun(TimeSpan.FromMilliseconds(20)));
        Assert.Equal(0, dispatcher.Drain());
        Assert.True(dispatcher.IsStopRequested);
    }

    [Fact]
    public void WaitAndRunBridgesTheScriptThreadAndTheQueue()
    {
        using var dispatcher = new ScriptDispatcher("q-pump");
        var box = new TextBox();
        var calls = 0;
        box.TextInput += (_, _) => calls++;
        dispatcher.Attach(box);

        Assert.False(dispatcher.WaitAndRun(TimeSpan.FromMilliseconds(20)));
        Assert.True(dispatcher.Post(new ControlEvent(box.HtmlElement.ID!, ControlEventKind.TextInput, Text: "pumped")));
        Assert.True(dispatcher.WaitAndRun(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, calls);
    }

    /// <summary>把 <paramref name="target"/> 抬到不小于 <paramref name="value"/>（无锁）。</summary>
    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target))
               && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
