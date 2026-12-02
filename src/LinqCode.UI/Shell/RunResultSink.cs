using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

/// <summary>把会话回调（结果块、状态）写回当前运行页签与状态栏。</summary>
internal sealed class RunResultSink : IResultSink
{
    private readonly IQueryRunHost _host;
    private readonly ILocalizer _localizer;
    private QueryTabViewModel? _tab;

    public RunResultSink(IQueryRunHost host, ILocalizer localizer)
    {
        _host = host;
        _localizer = localizer;
    }

    public void Attach(QueryTabViewModel tab) => _tab = tab;

    public void Detach() => _tab = null;

    /// <summary>把执行摘要落到状态栏与页签，并补上“运行成功但没有任何输出”的提示。</summary>
    public void ApplySummary(QueryTabViewModel tab, QueryExecutionSummary summary)
    {
        tab.ElapsedMs = (long)summary.Elapsed.TotalMilliseconds;
        _host.ElapsedText = _localizer.Format("Status.Elapsed", summary.Elapsed.TotalSeconds);

        switch (summary.Status)
        {
            case QueryStatus.Completed:
                _host.StatusText = _localizer["Status.Ready"];
                tab.StatusText = string.Empty;
                if (tab.Chunks.Count == 0)
                {
                    tab.AddChunk(ResultChunkFactory.Text(tab, _localizer["Results.NoOutput"]));
                }

                break;
            case QueryStatus.Cancelled:
                _host.StatusText = _localizer["Results.Cancelled"];
                tab.StatusText = _localizer["Results.Cancelled"];
                break;
            default:
                _host.StatusText = _localizer["Error.QueryFailed"];
                tab.StatusText = summary.Error?.Code ?? _localizer["Error.QueryFailed"];
                break;
        }
    }

    /// <summary>把无法映射的 <c>#:</c> 指令警告贴到结果区，避免“写了却没生效”的静默失败。</summary>
    public void ReportDirectiveWarnings(QueryTabViewModel tab, QueryDocument document)
    {
        if (document.Warnings.Count == 0)
        {
            return;
        }

        var lines = string.Join(Environment.NewLine, document.Warnings.Select(warning => "  " + warning));
        tab.AddChunk(ResultChunkFactory.Text(
            tab,
            _localizer.Format("Result.DirectiveWarnings", Environment.NewLine + lines)));
    }

    Task IResultSink.WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
    {
        _host.Post(() => Apply(chunk));
        return Task.CompletedTask;
    }

    /// <summary>宿主攒好的一批结果：一次投递到界面线程，不再每块唤醒一次 Dispatcher。</summary>
    Task IResultSink.WriteBatchAsync(IReadOnlyList<ResultChunk> chunks, CancellationToken cancellationToken)
    {
        if (chunks.Count == 0)
        {
            return Task.CompletedTask;
        }

        _host.Post(() =>
        {
            foreach (var chunk in chunks)
            {
                Apply(chunk);
            }
        });
        return Task.CompletedTask;
    }

    /// <summary>把一块结果落到对应页签（界面线程执行）。</summary>
    private void Apply(ResultChunk chunk)
    {
        var tab = _host.FindTab(chunk.QueryId) ?? _tab;
        if (tab is null)
        {
            return;
        }

        if (chunk.Kind == ResultPayloadKind.Sql)
        {
            tab.SetExecutedSql(chunk.Text ?? string.Empty);
            return;
        }

        tab.AddChunk(chunk);
    }

    Task IResultSink.WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken)
    {
        _host.Post(() =>
        {
            if (_tab is not { } tab)
            {
                return;
            }

            tab.StatusText = status.Message ?? status.Status.ToString();
            if (status.ElapsedMs > 0)
            {
                tab.ElapsedMs = status.ElapsedMs;
                _host.ElapsedText = _localizer.Format("Status.Elapsed", status.ElapsedMs / 1000.0);
            }
        });
        return Task.CompletedTask;
    }
}