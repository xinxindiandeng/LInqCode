using LinqCode.Abstractions.Results;

namespace LinqCode.Arc.Services.Documents;

/// <summary>
/// Arc 结果区的反向通道：脚本发来的命令与原生控件块的事件。
/// </summary>
/// <remarks>
/// 【为什么命令大多明确失败】原来的 Arc 用 WebView2 之外的方式显示结果，没有 DOM：
/// <c>Focus</c> / <c>SelectAll</c> / <c>Eval</c> / <c>Run</c> / <c>InvokeMethod</c> 没有落点。
/// 如实返回失败（脚本能看见原因），比假装成功、让脚本等一个永远不会来的值更诚实。
/// <para>
/// 【事件方向】控件点击 → <see cref="SendControlEventAsync"/> → 会话 → 脚本线程的调度器；
/// 与 WPF 版走的是同一套 <see cref="ControlEvent"/> 语义，脚本侧不需要知道前端是哪一个。
/// </para>
/// </remarks>
public sealed partial class ArcDocument : IControlCommandHost
{
    /// <summary>把一条控件事件送回正在运行的脚本。</summary>
    /// <param name="controlEvent">事件载荷。</param>
    /// <returns>脚本侧是否认领；<see langword="false"/> 时界面把控件标灰。</returns>
    public async Task<bool> SendControlEventAsync(ControlEvent controlEvent)
    {
        var session = _session;
        if (session is null || !IsRunning)
        {
            return false;
        }

        try
        {
            return await session.SendInputAsync(QueryId, controlEvent, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"控件事件发送失败：{ex}");
            return false;
        }
    }

    /// <inheritdoc />
    public Task<ControlCommandResult> RunCommandAsync(
        string queryId,
        ControlCommand command,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(queryId, QueryId, StringComparison.Ordinal))
        {
            return Task.FromResult(ControlCommandResult.Failed("这条命令不属于本页签。"));
        }

        switch (command.Kind)
        {
            case ControlCommandKind.ClearResults:
                // 命令从脚本线程发出，清空结果必须回到界面线程（集合有线程亲和性）。
                _post(ClearResults);
                return Task.FromResult(ControlCommandResult.Done());
            default:
                return Task.FromResult(ControlCommandResult.Failed(
                    "Arc 的结果区是原生控件，没有 DOM：Focus / SelectAll / Eval / Run / InvokeMethod / Copy 暂不可用。"));
        }
    }
}
