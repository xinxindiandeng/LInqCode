using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

/// <summary>运行协调器需要的主视图能力：当前页、连接、状态栏与结果查找。</summary>
internal interface IQueryRunHost
{
    QueryTabViewModel? SelectedTab { get; }

    ConnectionInfo? SelectedConnection { get; }

    bool IsRunning { get; set; }

    string StatusText { get; set; }

    string ElapsedText { get; set; }

    void Post(Action action);

    QueryTabViewModel? FindTab(string queryId);
}

internal sealed record QueryRunServices(
    IQueryCompiler Compiler,
    IQuerySessionFactory SessionFactory,
    ExecutionOptions ExecutionOptions,
    ILocalizer Localizer,
    IErrorReporter Reporter);

/// <summary>查询执行编排：会话生命周期、SQL/C# 两条管线与取消；结果回写交给 <see cref="RunResultSink"/>。</summary>
internal sealed class QueryRunCoordinator : IDisposable
{
    private readonly QueryRunServices _services;
    private readonly ReferenceResolver _references;
    private readonly RunConnectionResolver _connection;
    private readonly RunResultSink _sink;
    private readonly IQueryRunHost _host;
    private IQuerySession? _session;
    private CancellationTokenSource? _cancellation;
    private TaskCompletionSource? _runCompletion;

    public QueryRunCoordinator(
        QueryRunServices services,
        ReferenceResolver references,
        RunConnectionResolver connection,
        IQueryRunHost host)
    {
        _services = services;
        _references = references;
        _connection = connection;
        _host = host;
        _sink = new RunResultSink(host, services.Localizer);
    }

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

    public void Dispose()
    {
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = null;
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
        _cancellation?.Dispose();
        _cancellation = null;
        _sink.Detach();
        tab.IsRunning = false;
        _host.IsRunning = false;
        if (ReferenceEquals(_runCompletion, completion))
        {
            _runCompletion = null;
        }

        completion.TrySetResult();
    }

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

        var summary = await _session.ExecuteAsync(
                tab.QueryId,
                query,
                _sink,
                cancellationToken,
                connection)
            .ConfigureAwait(true);

        _sink.ApplySummary(tab, summary);
    }

    /// <summary>C# 管线的前半段：解析引用、编译、写诊断；返回 null 表示已经失败并写入结果区。</summary>
    private async Task<CompiledQuery?> CompileAsync(
        QueryTabViewModel tab,
        QueryDocument document,
        string queryDirectory,
        CancellationToken cancellationToken,
        string? entryPoint = null)
    {
        var references = await _references.ResolveAsync(tab, document, cancellationToken).ConfigureAwait(true);
        if (references is null)
        {
            return null;
        }

        _sink.ReportDirectiveWarnings(tab, document);

        var compileOptions = new CompileOptions
        {
            QueryDirectory = queryDirectory,
            AdditionalReferences = references.ToArray(),
            EmitPdb = true,
            Optimize = true,
            RuntimeVersion = document.Header.RuntimeVersion,
            EntryPoint = entryPoint,
        };

        var compileResult = await _services.Compiler.CompileAsync(document, compileOptions, cancellationToken)
            .ConfigureAwait(true);

        if (!compileResult.IsSuccess || compileResult.Query is null)
        {
            ResultChunkFactory.AddDiagnostics(tab, compileResult, _services.Localizer);
            _host.StatusText = _services.Localizer["Error.CompileFailed"];
            return null;
        }

        if (compileResult.MissingReferences.Count > 0)
        {
            tab.AddChunk(ResultChunkFactory.Text(
                tab,
                _services.Localizer.Format(
                    "Error.MissingReferences",
                    string.Join(", ", compileResult.MissingReferences))));
        }

        tab.SetCompiledQuery(compileResult.Query);
        return compileResult.Query;
    }
}