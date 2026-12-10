using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

internal sealed partial class QueryRunCoordinator : IDisposable
{
    // 运行入口：整篇/选区/重跑，BeginRun 与 EndRun 成对维护 isRunning 与完成信号。
    public async Task RunAsync(string? entryPoint = null)
    {
        var tab = _host.SelectedTab;
        if (tab is null || _host.IsRunning)
        {
            return;
        }

        var completion = BeginRun(tab);
        try
        {
            await ExecuteAsync(tab, _cancellation!.Token, entryPoint: entryPoint).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            _host.StatusText = _services.Localizer["Results.Cancelled"];
            tab.StatusText = _services.Localizer["Results.Cancelled"];
        }
        catch (Exception ex)
        {
            var reportId = _services.Reporter.Report(ex, "RunQuery");
            tab.AddChunk(ResultChunkFactory.Error(
                tab,
                _services.Localizer["Error.Unexpected"],
                $"{ex.Message} (Report {reportId})",
                ex.ToString()));
            _host.StatusText = _services.Localizer["Error.Unexpected"];
            tab.StatusText = _services.Localizer["Error.Unexpected"];
        }
        finally
        {
            EndRun(tab, completion);
        }
    }

    /// <summary>
    /// 执行选中：只编译 <paramref name="selection"/>，文件头（引用 / NuGet / 连接）沿用整篇。
    /// 没有选中时不静默跑整篇——状态栏给一句提示，比"跑了整个脚本"更容易理解。
    /// </summary>
    public async Task RunSelectionAsync(string selection)
    {
        var tab = _host.SelectedTab;
        if (tab is null || _host.IsRunning)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(selection))
        {
            _host.StatusText = _services.Localizer["Run.SelectionEmpty"];
            return;
        }

        var completion = BeginRun(tab);
        try
        {
            await ExecuteAsync(tab, _cancellation!.Token, selection).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            _host.StatusText = _services.Localizer["Results.Cancelled"];
            tab.StatusText = _services.Localizer["Results.Cancelled"];
        }
        catch (Exception ex)
        {
            var reportId = _services.Reporter.Report(ex, "RunSelection");
            tab.AddChunk(ResultChunkFactory.Error(
                tab,
                _services.Localizer["Error.Unexpected"],
                $"{ex.Message} (Report {reportId})",
                ex.ToString()));
            _host.StatusText = _services.Localizer["Error.Unexpected"];
            tab.StatusText = _services.Localizer["Error.Unexpected"];
        }
        finally
        {
            EndRun(tab, completion);
        }
    }

    private TaskCompletionSource BeginRun(QueryTabViewModel tab)
    {
        _host.IsRunning = true;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _runCompletion = completion;
        tab.IsRunning = true;
        tab.ClearResults();
        tab.EnsureResultsVisible();
        tab.HasRun = true;
        _sink.Attach(tab);
        _cancellation = new CancellationTokenSource();
        _host.StatusText = _services.Localizer["Status.Running"];
        _host.ElapsedText = string.Empty;
        return completion;
    }

    private void EndRun(QueryTabViewModel tab, TaskCompletionSource completion)
    {
        try
        {
            _cancellation?.Dispose();
            _cancellation = null;
            _sink.Detach();
            tab.IsRunning = false;
        }
        finally
        {
            // 【为什么复位要放 finally】tab.IsRunning 的通知会同步驱动结果区重建，
            // 而重建可能抛异常 —— 实测 WebView2 浏览器进程崩溃时，它的 getter 直接抛
            // InvalidOperationException，异常沿绑定回调冒到这里，把下面两行全跳过，
            // 界面就永久停在「运行中」，运行按钮再也不可用。宿主状态必须无条件复位。
            _host.IsRunning = false;
            if (ReferenceEquals(_runCompletion, completion))
            {
                _runCompletion = null;
            }

            completion.TrySetResult();
        }
    }
}