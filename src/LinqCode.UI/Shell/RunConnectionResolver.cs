using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

internal sealed record RunConnectionServices(
    Func<ConnectionInfo, CancellationToken, Task<QueryConnection>>? Resolve,
    ILocalizer Localizer,
    IErrorReporter Reporter);

/// <summary>运行前解析当前选中连接；失败时把原因写进结果区并降级为“未选连接”。</summary>
internal sealed class RunConnectionResolver
{
    private readonly IQueryRunHost _host;
    private readonly RunConnectionServices _services;

    public RunConnectionResolver(IQueryRunHost host, RunConnectionServices services)
    {
        _host = host;
        _services = services;
    }

    public async Task<RunConnection> ResolveAsync(QueryTabViewModel tab, CancellationToken cancellationToken)
    {
        if (_host.SelectedConnection is not { } selected)
        {
            return new RunConnection(true, null);
        }

        if (_services.Resolve is not { } resolve)
        {
            Report(tab, _services.Localizer["Error.ConnectionResolveFailed"], null);
            return new RunConnection(false, null);
        }

        try
        {
            return new RunConnection(true, await resolve(selected, cancellationToken).ConfigureAwait(true));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var reportId = _services.Reporter.Report(ex, "ResolveConnection");
            Report(tab, $"{ex.Message} (Report {reportId})", ex.ToString());
            return new RunConnection(false, null);
        }
    }

    private void Report(QueryTabViewModel tab, string details, string? stackTrace)
    {
        tab.AddChunk(ResultChunkFactory.Error(
            tab,
            _services.Localizer["Error.ConnectionResolveFailed"],
            details,
            stackTrace,
            ResultChunkFactory.UiError.ConnectionResolveFailed));
        _host.StatusText = _services.Localizer["Error.ConnectionResolveFailed"];
    }
}

/// <summary>连接解析结果；<c>Ok = false</c> 表示失败原因已写入结果区，不应继续执行。</summary>
internal readonly record struct RunConnection(bool Ok, QueryConnection? Connection);