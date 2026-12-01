using System.Diagnostics;
using LinqCode.Abstractions.Results;

namespace LinqCode.Runtime.Controls;

/// <summary>
/// 脚本侧发命令的唯一出口：找到当前查询 → 投一条命令 → 按需等结果。
/// </summary>
/// <remarks>
/// 【为什么要有这一层】<c>Focus</c> / <c>Eval</c> / <c>ClearResults</c> 分散在
/// <c>Control</c>、<c>HtmlElement</c>、<c>Util</c> 三处，但它们要做的事完全一样：
/// 弄清「我是哪个查询的」，把命令扔出去，需要值时等回来。这段逻辑写三遍就会长成三个版本 ——
/// 比如某处忘了超时、某处把失败当成功。
/// <para>
/// 【同步等待为什么是安全的】脚本线程本来就在等（<c>Util.ReadLine</c> 也在这里等），
/// 而宿主的命令执行走的是异步链路（进程内是 <c>Dispatcher.InvokeAsync</c>，
/// 跨进程是 RPC），不会反过来持有脚本线程。真正会死锁的是「在 UI 线程上同步等 UI 线程」，
/// 而脚本线程从来不是 UI 线程 —— 唯一例外是有人把脚本跑在 UI 线程上，
/// 那种情况下 <see cref="Send"/> 会先抛出来，而不是卡死十秒。
/// </para>
/// </remarks>
internal static class ControlInterop
{
    /// <summary>命令的等待上限。</summary>
    /// <remarks>
    /// 【为什么是 10 秒】正常一次 DOM 求值在毫秒级；十秒还没回来只有两种情况：
    /// 宿主正忙（比如 WebView 在导航，脚本被阻塞在别处）或者那条路已经断了。
    /// 两种情况都该让脚本尽快看到失败，而不是无限期挂着 —— 用户看到的是「查询卡住不动」，
    /// 没有任何线索说明它在等一条永远不会回来的消息。
    /// <para>
    /// 可写是为了测试：验证「等不到就抛」不该真的空等十秒。
    /// </para>
    /// </remarks>
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>当前查询的标识；不在查询里时返回 <see langword="null"/>。</summary>
    /// <remarks>
    /// 优先 <c>ResultsWriter.Current</c>：它一定属于某个正在跑的查询。
    /// 退回到 <c>ScriptDispatcher.Current</c> 是为了「只登记了调度器的局部渲染」与单测 ——
    /// 那些场景没有 writer，但仍可能想验证「命令发出去了没有」。
    /// </remarks>
    public static string? CurrentQueryId =>
        LinqCode.Runtime.Results.ResultsWriter.Current?.QueryId
        ?? ScriptDispatcher.Current?.QueryId;

    /// <summary>
    /// 发一条命令并等待结果；没有结果区接管时抛 <see cref="NotSupportedException"/>。
    /// </summary>
    /// <param name="command">命令内容。</param>
    /// <param name="memberName">发起命令的成员名，仅用于异常消息。</param>
    /// <exception cref="NotSupportedException">没有结果区接管命令通道，或结果区执行失败。</exception>
    /// <exception cref="TimeoutException">命令在 <see cref="Timeout"/> 内没有回应。</exception>
    public static ControlCommandResult Send(ControlCommand command, string memberName)
    {
        ArgumentNullException.ThrowIfNull(command);
        var result = SendOrDefault(command, memberName)
            ?? throw new NotSupportedException(
                $"{memberName} 需要结果区执行脚本，但当前没有结果区接管命令通道"
                + "（脚本可能不在查询中运行，或当前前端不支持执行脚本）。");

        if (!result.Ok)
        {
            throw new NotSupportedException(
                $"{memberName} 执行失败：{result.Error ?? "结果区没有给出原因"}");
        }

        return result;
    }

    /// <summary>
    /// 发一条命令并尽力而为：没有结果区接管时返回 <see langword="null"/>，结果区拒绝执行只记调试输出。
    /// </summary>
    /// <remarks>
    /// 给「不需要结果」的命令用（<c>Focus</c> / <c>Run</c> / <c>ClearResults</c>）。
    /// 参考实现里这些成员本来就是发出去不等回执的，JS 那边报错也不会回到脚本；
    /// 把它们改成抛异常，等于让「焦点没移过去」这种小事把整个查询终结掉。
    /// <para>
    /// 【唯一的例外是超时】结果区连回应都没有，说明通道断了而不是「JS 报了个错」——
    /// 这时候继续往下跑，脚本拿着一个已经失效的结果区一路写下去，错会以更难查的形状出现。
    /// </para>
    /// </remarks>
    /// <param name="command">命令内容。</param>
    /// <param name="memberName">发起命令的成员名。</param>
    /// <exception cref="TimeoutException">命令在 <see cref="Timeout"/> 内没有回应。</exception>
    public static ControlCommandResult? SendOrDefault(ControlCommand command, string memberName)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (CurrentQueryId is not { } queryId)
        {
            Debug.WriteLine($"{memberName}: 不在查询内，命令丢弃。");
            return null;
        }

        var task = ScriptSessions.RunCommandAsync(queryId, command, CancellationToken.None);
        if (task.IsCompleted)
        {
            return Finish(task, memberName);
        }

        if (!task.Wait(Timeout))
        {
            // 【为什么用超时兜底而不是先检测线程】唯一会真死锁的场景是「在 UI 线程上同步等 UI 线程」，
            // 而那个判断需要认出 WPF / Avalonia 的同步上下文 —— 库层认不出来。
            // 有上限的等待把这个场景从「永久卡住」降级成「十秒后报一条能看懂的错」。
            throw new TimeoutException(
                $"{memberName} 在 {Timeout.TotalSeconds:0.##} 秒内没有收到结果区的回应。"
                + "若在界面线程上同步调用该成员，会与结果区的命令执行互相等待。");
        }

        return Finish(task, memberName);
    }

    /// <summary>
    /// 发一条必须拿到<b>值</b>的命令：失败、超时、空值都算失败。
    /// </summary>
    /// <param name="command">命令内容。</param>
    /// <param name="memberName">发起命令的成员名。</param>
    /// <exception cref="NotSupportedException">结果区没有执行该命令。</exception>
    public static string? SendForValue(ControlCommand command, string memberName) =>
        Send(command, memberName).Value;

    /// <summary>
    /// 异步版：不阻塞脚本线程，等结果区回来。
    /// </summary>
    /// <remarks>
    /// 给 <c>EvalAsync</c> 这类本来就返回 <see cref="Task"/> 的成员用 ——
    /// 它们存在的意义正是「别把脚本线程挡住」，用同步版本实现等于把签名骗人。
    /// </remarks>
    /// <param name="command">命令内容。</param>
    /// <param name="memberName">发起命令的成员名。</param>
    public static async Task<ControlCommandResult> SendAsync(ControlCommand command, string memberName)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (CurrentQueryId is not { } queryId)
        {
            throw new NotSupportedException(
                $"{memberName} 需要结果区执行脚本，但当前没有结果区接管命令通道。");
        }

        ControlCommandResult result;
        try
        {
            result = await ScriptSessions.RunCommandAsync(queryId, command, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new NotSupportedException($"{memberName} 执行失败：{ex.Message}", ex);
        }

        if (!result.Ok)
        {
            throw new NotSupportedException(
                $"{memberName} 执行失败：{result.Error ?? "结果区没有给出原因"}");
        }

        return result;
    }

    private static ControlCommandResult? Finish(Task<ControlCommandResult> task, string memberName)
    {
        if (task.IsFaulted)
        {
            // RPC 断线、前端抛异常：对脚本来说是「这条命令没成」。
            var reason = task.Exception?.GetBaseException().Message ?? "未知错误";
            Debug.WriteLine($"{memberName}: 命令执行失败 {reason}");
            throw new NotSupportedException($"{memberName} 执行失败：{reason}", task.Exception);
        }

        var result = task.Result;
        if (!result.Ok)
        {
            Debug.WriteLine($"{memberName}: 结果区拒绝执行 {result.Error}");
        }

        return result;
    }
}
