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
internal sealed partial class QueryRunCoordinator : IDisposable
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

    public void Dispose()
    {
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = null;
    }
}