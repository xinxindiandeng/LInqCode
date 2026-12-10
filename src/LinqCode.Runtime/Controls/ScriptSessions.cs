using System.Collections.Concurrent;

namespace LinqCode.Runtime.Controls;

/// <summary>
/// 正在进行的查询 → 事件调度器（进程内注册表）。
/// </summary>
/// <remarks>
/// 【为什么用注册表而不是把调度器塞进返回值】事件从结果区回到脚本有两条路：
/// 进程内（<c>LocalQuerySession</c>）与跨进程（<c>ProcessQuerySession</c> → 宿主）。
/// 两条路手里都只有 <c>queryId</c>；把调度器挂在这个 id 上，
/// 两条路就共用同一份查找逻辑，不必各自维护一套「谁在跑」的映射。
/// <para>
/// 【生命周期】<c>QueryExecutor</c> 在查询开始前登记、结束时注销。
/// 保活期间不注销 —— 那正是「脚本跑完了但控件还能点」的时间窗。
/// </para>
/// </remarks>
public static class ScriptSessions
{
    private static readonly ConcurrentDictionary<string, ScriptDispatcher> Registry = new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, Abstractions.Results.IControlCommandHost> Hosts =
        new(StringComparer.Ordinal);

    /// <summary>登记一个查询的调度器（同 id 重复登记时以最新的为准）。</summary>
    /// <param name="dispatcher">要登记的调度器。</param>
    public static void Register(ScriptDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        Registry[dispatcher.QueryId] = dispatcher;
    }

    /// <summary>注销；会话已结束时调用。</summary>
    /// <param name="queryId">查询标识。</param>
    public static void Unregister(string? queryId)
    {
        if (!string.IsNullOrEmpty(queryId))
        {
            Registry.TryRemove(queryId, out _);
        }
    }

    /// <summary>按查询标识查调度器；没有正在进行的查询时返回 <see langword="null"/>。</summary>
    /// <param name="queryId">查询标识。</param>
    public static ScriptDispatcher? Find(string? queryId) =>
        !string.IsNullOrEmpty(queryId) && Registry.TryGetValue(queryId, out var dispatcher) ? dispatcher : null;

    /// <summary>
    /// 把一条事件送到对应查询的调度器；查询不在或控件未登记时返回 <see langword="false"/>。
    /// </summary>
    /// <param name="queryId">查询标识。</param>
    /// <param name="controlEvent">事件载荷。</param>
    public static bool Dispatch(string? queryId, Abstractions.Results.ControlEvent controlEvent) =>
        Find(queryId)?.Post(controlEvent) ?? false;

    /// <summary>当前登记的查询标识（诊断与测试用）。</summary>
    public static IReadOnlyCollection<string> Ids => [.. Registry.Keys];

    /// <summary>
    /// 某个查询是否已有结果区接管 —— 也就是「有没有人能把事件投进来」。
    /// </summary>
    /// <remarks>
    /// 【为什么用命令通道当信号】真正的判据是「结果区在不在」，而这件事恰好只有接管命令通道的
    /// 那一端知道：界面在运行前登记它（<c>QueryRunCoordinator</c>），CLI 与 Arc 从不登记。
    /// 两件事都由同一个对象承担，所以复用这一个信号比另立一个「谁能在结果区点按钮」的注册表
    /// 更难漏 —— 不会出现「登记了命令宿主却没人投事件」的半截状态。
    /// <para>
    /// 用在保活判定上：没有它的时候等下去等于等一个永远不会来的点击（<c>lprun</c> 实测 30 秒被杀、
    /// exit=124），而脚本这一侧完全没有办法预见到「我这句 <c>Dump</c> 在不支持交互的宿主里跑」。
    /// </para>
    /// </remarks>
    /// <param name="queryId">查询标识。</param>
    public static bool HasCommandHost(string? queryId) =>
        !string.IsNullOrEmpty(queryId) && Hosts.ContainsKey(queryId);

    /// <summary>
    /// 登记某个查询的命令执行者（反向通道的出口）。
    /// </summary>
    /// <remarks>
    /// 【为什么按 queryId 而不是全局单例】同一个前端可能同时挂着多个结果区，
    /// 而脚本发来的命令只该落在它自己那一块上。按 id 登记，
    /// 「命令发错了窗口」就变成一次查表失败（返回失败），而不是悄悄聚焦到别的页签上。
    /// <para>
    /// 【谁调用】进程内由 <c>LocalQuerySession</c> 直接登记；跨进程由宿主收到
    /// <c>ExecuteQuery</c> 时把 RPC 转发器登记进来 —— 两条路都在「查询开始」那一点上做，
    /// 所以脚本侧只管按 id 查，不必知道自己跑在哪个进程里。
    /// </para>
    /// </remarks>
    /// <param name="queryId">查询标识。</param>
    /// <param name="host">执行者；<see langword="null"/> 等价于撤销。</param>
    public static void AttachHost(string? queryId, Abstractions.Results.IControlCommandHost? host)
    {
        if (string.IsNullOrEmpty(queryId))
        {
            return;
        }

        if (host is null)
        {
            Hosts.TryRemove(queryId, out _);
            return;
        }

        Hosts[queryId] = host;
    }

    /// <summary>
    /// 把一条脚本命令送到对应的前端；没有前端接管时返回失败结果。
    /// </summary>
    /// <remarks>
    /// 【为什么返回失败而不抛】调用点有两种完全不同的期望：<c>Run</c> / <c>Focus</c> 这类
    /// 不需要结果的命令，失败就是「什么也没发生」，抛出去等于让脚本因为一次焦点移动而崩；
    /// <c>Eval</c> 这类要结果的命令必须报错，但那个判断该由调用点做（它知道自己要什么），
    /// 而不是在这里一刀切。
    /// </remarks>
    /// <param name="queryId">查询标识。</param>
    /// <param name="command">命令内容。</param>
    /// <param name="cancellationToken">取消标记。</param>
    public static Task<Abstractions.Results.ControlCommandResult> RunCommandAsync(
        string? queryId,
        Abstractions.Results.ControlCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrEmpty(queryId) || !Hosts.TryGetValue(queryId, out var host))
        {
            return Task.FromResult(Abstractions.Results.ControlCommandResult.Failed(
                "没有结果区接管命令通道（脚本可能不在查询中运行，或前端不支持执行脚本）。"));
        }

        return host.RunCommandAsync(queryId, command, cancellationToken);
    }
}
