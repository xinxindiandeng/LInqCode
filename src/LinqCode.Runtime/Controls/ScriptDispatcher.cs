using System.Collections.Concurrent;
using System.Diagnostics;
using LinqCode.Abstractions.Results;
using LINQPad.Controls;

namespace LinqCode.Runtime.Controls;

/// <summary>
/// 脚本线程的事件调度器：结果区的交互事件先排队，再由脚本侧的等待循环串行执行。
/// </summary>
/// <remarks>
/// 【为什么必须有这一层】结果区在宿主线程（WPF 的 UI 线程 / RPC 的读线程），
/// 而处理器的代码在脚本程序集里、且脚本作者默认「我的 handler 不会被两个线程同时跑」。
/// 直接把事件丢到线程池等于把两个默认约定一起破掉：顺序乱了，重入也有了。
/// <para>
/// 【执行在哪条线程】谁在 <see cref="WaitAsync"/> 里等，就在谁的线程上跑 ——
/// 目前是 <c>QueryExecutor</c> 的保活循环。没有等待者时事件只排队不执行，
/// 恢复等待后按排队顺序补跑，不丢事件。
/// </para>
/// <para>
/// 【为什么不复用 <c>SynchronizationContext</c>】脚本执行时同步上下文是<b>被故意摘掉</b>的
/// （见 <c>QueryExecutor.RunAsync</c> 的死锁注释），装一个自定义上下文会让脚本里的
/// <c>await</c> 续延也回到这里，等于把「查询体」和「事件处理器」缝在一条队列上，
/// 保活期间任何一次 <c>await</c> 都会卡住事件。
/// </para>
/// </remarks>
public sealed partial class ScriptDispatcher : IDisposable
{
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);
    private readonly Dictionary<string, Control> _controls = new(StringComparer.Ordinal);
    private readonly Lock _controlsGate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Action<Exception>? _onError;
    private static readonly AsyncLocal<ScriptDispatcher?> Ambient = new();

    private readonly ConcurrentDictionary<string, byte> _handlerIds = new(StringComparer.Ordinal);
    private volatile bool _keepAlive;
    private volatile bool _stopped;
    private int _attached;
    private int _disposed;

    /// <summary>用查询标识与错误回调构造。</summary>
    /// <param name="queryId">所属查询。</param>
    /// <param name="onError">处理器抛出的异常往哪儿送；<see langword="null"/> 表示只写调试输出。</param>
    public ScriptDispatcher(string queryId, Action<Exception>? onError = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queryId);
        QueryId = queryId;
        _onError = onError;
    }

    /// <summary>
    /// 当前异步流上的调度器：控件渲染时靠它「自己登记自己」。
    /// </summary>
    /// <remarks>
    /// 【为什么不只依赖 <c>ResultsWriter.Current</c>】控件在 <c>ToHtml()</c> 里登记，
    /// 而 <c>ToHtml()</c> 也会被单测、导出、<c>Util.ToHtmlString</c> 调用 ——
    /// 那些场景没有 writer，但可能仍需要登记（比如只想验「嵌套控件会不会被漏掉」）。
    /// 两条来源都留着：有 writer 用 writer 的，没有就退回这里。
    /// </remarks>
    public static ScriptDispatcher? Current
    {
        get => Ambient.Value;
        set => Ambient.Value = value;
    }

    /// <summary>所属查询标识。</summary>
    public string QueryId { get; }

    /// <summary>脚本是否要求「跑完别结束，等用户操作」（<c>Util.KeepRunning()</c>）。</summary>
    public bool KeepAliveRequested => _keepAlive;

    /// <summary>已登记过事件的控件数量（含未绑处理器的）。</summary>
    public int AttachedCount => Volatile.Read(ref _attached);

    /// <summary>已登记且<b>绑了处理器</b>的控件数量 —— 决定「脚本跑完要不要继续等」。</summary>
    public int HandlerCount => _handlerIds.Count;

    /// <summary>结果区是否已就绪（收到过任意控件的 <c>Ready</c> 回报）。</summary>
    public bool IsRendered { get; private set; }

    /// <summary>是否需要保活：脚本显式要求，或页面上有活着的处理器在等人点。</summary>
    /// <remarks>
    /// 【为什么「有处理器」也算】参考实现的语义是「结果区还能点，就把会话留着」。
    /// 只认显式的 <c>KeepRunning()</c> 会让最常见的写法
    /// （<c>new Button("查", b =&gt; …).Dump()</c> 之后脚本自然结束）变成点了没反应 ——
    /// 而作者没有理由预见到「我还得再写一行保活」。
    /// </remarks>
    public bool WantsKeepAlive => !_stopped && (_keepAlive || HandlerCount > 0);

    /// <summary>保活请求：脚本跑完之后不结束，继续处理结果区事件。</summary>
    public void RequestKeepAlive() => _keepAlive = true;

    /// <summary>结束保活（<c>Util.StopRunning()</c>）。</summary>
    public void RequestStop()
    {
        // 标记优先于「还有几个处理器」：用户明确要求结束时，页面上剩多少控件都不该把它拉回来。
        _keepAlive = false;
        _stopped = true;
        try
        {
            _stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已经结束，忽略。
        }
        finally
        {
            // 释放一次信号，让等待循环有机会看到取消标记。
            Wake();
        }
    }

    /// <summary>登记一个会渲染到结果区的控件；只登记「绑了处理器」的，其余不占内存。</summary>
    /// <remarks>
    /// 由 <c>Control.RenderInto</c> 在拼标记时调用 ——
    /// 「渲染过」正是「用户可能在浏览器里点到它」的充要条件，比在构造时登记更准
    /// （构造了但没 Dump 的控件永远不会出现在页面上）。
    /// </remarks>
    /// <param name="control">要登记的控件。</param>
    public void Attach(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (control.EnsureRenderedId() is not { } id)
        {
            // 没有渲染 id 说明它不需要事件回传（静态控件），登记了也永远收不到消息。
            return;
        }

        lock (_controlsGate)
        {
            if (!_controls.TryAdd(id, control))
            {
                // 同一个控件被 Dump 两次：id 复用，覆盖成最近一次渲染的那棵树即可。
                _controls[id] = control;
            }
        }

        Interlocked.Increment(ref _attached);

        // 只记「真绑了处理器」的：渲染一堆静态控件不该把会话挂住。
        if (control.HasHandlers)
        {
            _handlerIds[id] = 0;
        }
    }

    /// <summary>
    /// 撤销登记（控件已经收线，不再需要保活）。
    /// </summary>
    /// <remarks>
    /// 【为什么必须有】<see cref="Util.ReadLine"/> 用一次文本框就收线，
    /// 但「绑过处理器」这件事会一直留在账上 —— 不清掉，脚本跑完后会话永远不结束，
    /// 用户看到的是「查询一直在运行」而且停不下来。
    /// </remarks>
    /// <param name="control">要撤销的控件。</param>
    public void Detach(Control? control)
    {
        if (control?.EnsureRenderedId() is { } id)
        {
            _handlerIds.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// 投递一条来自结果区的事件；控件未登记时返回 <see langword="false"/>。
    /// </summary>
    /// <remarks>宿主线程调用；真正的执行发生在 <see cref="WaitAsync"/> 的循环里。</remarks>
    /// <param name="controlEvent">事件载荷。</param>
    public bool Post(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);

        Control? control;
        lock (_controlsGate)
        {
            _controls.TryGetValue(controlEvent.ControlId, out control);
        }

        if (control is null)
        {
            return false;
        }

        if (controlEvent.Kind == ControlEventKind.Ready)
        {
            IsRendered = true;
        }

        Post(() => control.ApplyEvent(controlEvent));
        return true;
    }

    /// <summary>把 <see cref="Current"/> 临时指向本实例，释放时还原（测试与局部渲染用）。</summary>
    public IDisposable Use()
    {
        var previous = Current;
        Current = this;
        return new Scope(previous);
    }

    /// <summary>直接投递一段工作（脚本侧停顿时也要能被执行）。</summary>
    /// <param name="work">要执行的工作。</param>
    internal void Post(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (Volatile.Read(ref _disposed) != 0)
        {
            // 查询已经结束、调度器已释放：丢掉而不是排进一个再也不会被读的队列。
            return;
        }

        _queue.Enqueue(work);
        Wake();
    }
}
