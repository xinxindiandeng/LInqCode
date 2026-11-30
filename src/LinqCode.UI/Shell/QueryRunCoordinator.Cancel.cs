using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

internal sealed partial class QueryRunCoordinator : IDisposable
{
    // 取消：先取消再重跑、单纯取消、只发信号。令牌每次运行重建，取消后不复用。
    /// <summary>取消当前执行并在其真正收尾后重新运行，避免同一标签页并发跑两份。</summary>
    public async Task CancelAndRunAsync()
    {
        if (_host.IsRunning)
        {
            var completion = _runCompletion;
            await CancelAsync().ConfigureAwait(true);
            if (completion is not null)
            {
                // 宿主无响应时不要把界面卡死：最多等 5 秒，与 Avalonia 版一致。
                try
                {
                    await completion.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                }
                catch (TimeoutException)
                {
                }
            }
        }

        if (!_host.IsRunning)
        {
            await RunAsync().ConfigureAwait(true);
        }
    }

    public async Task CancelAsync()
    {
        _host.StatusText = _services.Localizer["Results.Cancelled"];
        _cancellation?.Cancel();
        if (_session is not null)
        {
            await _session.CancelAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>关窗时先中断执行，再释放宿主会话。</summary>
    public void CancelPending() => _cancellation?.Cancel();
}