using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

internal sealed partial class QueryRunCoordinator : IDisposable
{
    // 执行：查询/SQL/CLR 三条路径共用同一套异常归一与结果落盘。
    private async Task ExecuteAsync(
        QueryTabViewModel tab,
        CancellationToken cancellationToken,
        string? codeOverride = null,
        string? entryPoint = null)
    {
        // 执行选中：只换正文；Program 由 ForSelection 内部降级为语句块（头部走副本）。
        var document = codeOverride is null ? tab.Document : tab.Document.ForSelection(codeOverride);
        var kind = QueryKindDetector.Detect(document);

        var queryDirectory = string.IsNullOrEmpty(tab.FilePath)
            ? Environment.CurrentDirectory
            : Path.GetDirectoryName(Path.GetFullPath(tab.FilePath))!;

        var connection = await _connection.ResolveAsync(tab, cancellationToken).ConfigureAwait(true);
        if (!connection.Ok)
        {
            return;
        }

        if (kind == QueryKind.Sql)
        {
            await ExecuteSqlAsync(tab, document, connection.Connection, cancellationToken).ConfigureAwait(true);
            return;
        }

        await ExecuteClrAsync(tab, document, queryDirectory, connection.Connection, cancellationToken, entryPoint)
            .ConfigureAwait(true);
    }

    private async Task ExecuteSqlAsync(
        QueryTabViewModel tab,
        QueryDocument document,
        QueryConnection? connection,
        CancellationToken cancellationToken)
    {
        if (connection is null)
        {
            tab.AddChunk(ResultChunkFactory.Error(
                tab,
                _services.Localizer["Error.SqlNeedsConnection"],
                _services.Localizer["Error.SqlNeedsConnectionDetail"],
                null,
                ResultChunkFactory.UiError.ConnectionRequired));
            _host.StatusText = _services.Localizer["Error.SqlNeedsConnection"];
            return;
        }

        _session ??= _services.SessionFactory.Create(_services.ExecutionOptions);
        await _session.StartAsync(cancellationToken).ConfigureAwait(true);

        var summary = await _session.ExecuteSqlAsync(
                tab.QueryId,
                document.Code,
                connection,
                _sink,
                cancellationToken)
            .ConfigureAwait(true);

        _sink.ApplySummary(tab, summary);
    }

    private async Task ExecuteClrAsync(
        QueryTabViewModel tab,
        QueryDocument document,
        string queryDirectory,
        QueryConnection? connection,
        CancellationToken cancellationToken,
        string? entryPoint = null)
    {
        var query = await CompileAsync(tab, document, queryDirectory, cancellationToken, entryPoint).ConfigureAwait(true);
        if (query is null)
        {
            return;
        }

        _session ??= _services.SessionFactory.Create(_services.ExecutionOptions);
        await _session.StartAsync(cancellationToken).ConfigureAwait(true);

        // 结果区的控件事件走这条回调回到脚本。用局部变量捕获，避免 _session 之后被换掉时闭包指向旧值。
        var session = _session;
        tab.ControlInput = controlEvent =>
            session.SendInputAsync(tab.QueryId, controlEvent, CancellationToken.None);

        // 反向通道：脚本里的 Focus / Eval 要落到本页签的结果区上。
        // 页面还没创建时 CommandHost 为 null，此时命令会明确失败（见 ScriptSessions.RunCommandAsync）。
        session.AttachCommandHost(tab.CommandHost);

        var summary = await _session.ExecuteAsync(
                tab.QueryId,
                query,
                _sink,
                cancellationToken,
                connection)
            .ConfigureAwait(true);

        _sink.ApplySummary(tab, summary);
    }
}