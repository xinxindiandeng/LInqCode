using System.Runtime.InteropServices;
using LinqCode.Abstractions.Results;
using LinqCode.Localization;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

/// <summary>
/// 反向通道的落点：把脚本发来的语义命令交给 <see cref="ControlCommandScript"/> 翻译，
/// 在自己的 WebView 上执行。
/// </summary>
/// <remarks>
/// 【翻译为什么在界面这一层】命令里只有「聚焦 / 求值 / 调方法」这层意图，
/// 真正懂 DOM 的是这里 —— 元素怎么找、参数怎么拼、返回值怎么变成文本，全在 WebView 里。
/// 把这段逻辑放到脚本侧，等于让脚本线程拼 JS 字符串，那它就得知道页面结构；
/// 将来接 Avalonia 自绘也是这样换一个翻译器，命令协议不用动。
/// <para>
/// 【一律走 UI 线程】进程内时这条调用直接来自脚本线程，<c>ExecuteScriptAsync</c>
/// 只接受在创建 WebView 的线程上调用。用 <see cref="System.Windows.Threading.Dispatcher.CheckAccess"/>
/// 分快慢两路，已经在 UI 线程上就直接执行，省掉一次排队。
/// </para>
/// <para>
/// 【失败返回结果而不是抛】调用方是脚本线程，它正阻塞在一条命令上等回应；
/// 抛异常会让它在 RPC 层看到一条与本意无关的「远程调用失败」，
/// 而带原因的失败能一路传到脚本作者的异常消息里。
/// </para>
/// </remarks>
public partial class ResultsView
{
    /// <inheritdoc />
    public Task<ControlCommandResult> RunCommandAsync(
        string queryId,
        ControlCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // 命令只对自己的查询有效：多页签时发错窗口，宁可直接失败，
        // 也不要在别的页签上聚焦一个同名元素（用户会看到「焦点跑到另一页去了」）。
        if (_viewModel is null || !string.Equals(_viewModel.QueryId, queryId, StringComparison.Ordinal))
        {
            return Task.FromResult(ControlCommandResult.Failed(
                LocalizationHub.Current?["Control.NotOwned"] ?? "命令不属于本结果区。"));
        }

        // 清空结果区是页签自己的事，不必绕 WebView：那条路要等一整个导航周期。
        if (command.Kind == ControlCommandKind.ClearResults)
        {
            return this.Dispatcher
                .InvokeAsync(() =>
                {
                    _viewModel.ClearResults();
                    return ControlCommandResult.Done();
                })
                .Task;
        }

        return this.Dispatcher.CheckAccess()
            ? ExecuteCommandCoreAsync(command)
            : this.Dispatcher.InvokeAsync(() => ExecuteCommandCoreAsync(command)).Task.Unwrap();
    }

    private async Task<ControlCommandResult> ExecuteCommandCoreAsync(ControlCommand command)
    {
        if (Core is not { } core)
        {
            return ControlCommandResult.Failed(
                LocalizationHub.Current?["Control.NotReady"] ?? "结果区还没有加载完成（WebView 未初始化）。");
        }

        try
        {
            var raw = await core.ExecuteScriptAsync(ControlCommandScript.Build(command)).ConfigureAwait(true);
            return ControlCommandScript.Parse(raw);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or COMException)
        {
            // 导航中执行脚本、WebView 已释放：都属于「这会儿执行不了」，不是脚本写错了。
            return ControlCommandResult.Failed(
                LocalizationHub.Current?.Format("Control.ScriptExecutionFailed", ex.Message)
                    ?? "结果区执行脚本失败：" + ex.Message);
        }
    }
}
