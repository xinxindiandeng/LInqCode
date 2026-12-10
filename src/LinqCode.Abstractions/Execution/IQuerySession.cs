using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Results;

namespace LinqCode.Abstractions.Execution;

/// <summary>一次执行会话。GUI 与宿主进程之间的边界。</summary>
public interface IQuerySession : IAsyncDisposable
{
    string SessionId { get; }

    bool IsRunning { get; }

    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>执行编译产物；结果通过 sink 流式写回。</summary>
    /// <param name="arguments">传给脚本入口（<c>Main(string[])</c>）的命令行参数；null 视为空数组。</param>
    Task<QueryExecutionSummary> ExecuteAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        CancellationToken cancellationToken,
        QueryConnection? connection = null,
        IReadOnlyList<string>? arguments = null);

    /// <summary>执行纯 SQL 查询。SQL 不经 Roslyn，结果按结果集写入网格块。</summary>
    Task<QueryExecutionSummary> ExecuteSqlAsync(
        string queryId,
        string sql,
        QueryConnection connection,
        IResultSink sink,
        CancellationToken cancellationToken);

    /// <summary>先软取消；超时后由 CancelController 强杀宿主。</summary>
    Task CancelAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 把一条结果区控件事件送到正在运行的那个查询。
    /// </summary>
    /// <remarks>
    /// 【为什么在会话上而不是在结果通道上】结果通道是单向的（宿主 → 界面），
    /// 事件方向相反，而且要能回答「有没有认领」—— 认领失败时界面该把控件标灰，
    /// 而不是让用户继续点一个不会再有任何反应的按钮。
    /// </remarks>
    /// <param name="queryId">事件属于哪个查询。</param>
    /// <param name="controlEvent">事件载荷。</param>
    /// <param name="cancellationToken">取消标记。</param>
    /// <returns>宿主是否找到并投递给了对应控件。</returns>
    Task<bool> SendInputAsync(string queryId, ControlEvent controlEvent, CancellationToken cancellationToken);

    /// <summary>
    /// 告诉会话「脚本发来的命令由谁执行」（<c>HtmlElement.Eval</c> / <c>Control.Focus</c> 的反方向）。
    /// </summary>
    /// <remarks>
    /// 【为什么与 <see cref="SendInputAsync"/> 不对称】事件回传是「界面主动推、宿主要能拒绝」，
    /// 所以做成一次带返回值的调用；命令是「脚本主动要、界面只是执行器」，
    /// 界面没有拒绝的余地，只能在执行时失败。把执行器注册进去，
    /// 脚本侧发起命令时就无须知道当前是进程内还是跨进程。
    /// <para>
    /// 【为什么放在会话上而不是结果通道上】进程内与跨进程都要注册执行器，
    /// 而这两条路唯一的共同点就是它们都实现这个接口。挂在别处就得各写一遍。
    /// </para>
    /// </remarks>
    /// <param name="host">命令执行者；传 <see langword="null"/> 表示撤销（脚本侧命令会失败）。</param>
    void AttachCommandHost(IControlCommandHost? host);
}
