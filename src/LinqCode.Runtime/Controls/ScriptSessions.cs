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
}
