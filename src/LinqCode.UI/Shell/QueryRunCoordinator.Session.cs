using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

internal sealed partial class QueryRunCoordinator : IDisposable
{
    // 会话释放：进程隔离模式下这一步决定子进程会不会漏。
    /// <summary>关窗时释放宿主会话。</summary>
    public async Task DisposeSessionAsync()
    {
        _cancellation?.Cancel();
        if (_session is not null)
        {
            await _session.DisposeAsync().ConfigureAwait(false);
            _session = null;
        }
    }
}