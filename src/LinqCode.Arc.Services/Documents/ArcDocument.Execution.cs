using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    /// <remarks>
    /// 结果块是流式到达的（一块一块 <c>Add</c>），但「整体重排」（改折叠层级）必须走
    /// <see cref="BulkObservableCollection{T}.ReplaceAll"/>：逐条 Clear+Add 会发 N 次通知，
    /// 界面在两次通知之间重入就会撞上「集合已修改」。
    /// </remarks>
    public BulkObservableCollection<DocumentResult> Results { get; } = new();

    public bool HasResults => Results.Count > 0;

    public string ResultCountText => Results.Count == 0
        ? Loc("Results.NoneYet", "暂无结果")
        : ArcLocalizationHub.Current?.Format("Results.BlockCount", Results.Count) ?? $"{Results.Count} 个结果块";

    public RelayCommand RunCommand { get; }

    public RelayCommand CancelCommand { get; }

    /// <summary>把本标签切到前台。命令挂在文档自己身上，标签模板里就不用写父级绑定。</summary>
    public RelayCommand SelectCommand { get; }

    /// <summary>关闭本标签。宿主负责真正移除，并在关掉最后一个时补一个空白文档。</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>最近一次运行收到的原始 HTML 块（验收用：把前端解析结果与原文对照）。</summary>
    internal List<string> RawHtml { get; } = new();

    /// <summary>
    /// 编译并执行当前文本。返回的 Task 在结果全部写回后完成，离屏验收据此判断「跑完了」。
    /// </summary>
    public Task RunAsync() => RunCoreAsync(null);

    /// <summary>Script 菜单的「运行 MainN()」：指定入口，其余流程与 F5 一致。</summary>
    public Task RunEntryAsync(string entryPoint) => RunCoreAsync(null, entryPoint);

    /// <summary>
    /// 执行选中：只编译 <paramref name="selection"/> 这段文本，文件头（引用 / NuGet / 连接）沿用整篇。
    /// </summary>
    /// <remarks>
    /// 选中片段通常没有 <c>Main</c>，所以 <see cref="QueryKind.Program"/> 会降级成语句块执行——
    /// 直接拒绝等于让用户「选中一段却跑不了」，降级至少能跑通不依赖 Main 局部变量的片段。
    /// </remarks>
    public Task RunSelectionAsync(string selection) => RunCoreAsync(selection);

    private async Task RunCoreAsync(string? codeOverride, string? entryPoint = null)
    {
        if (IsRunning || Debug.IsActive)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        IsRunning = true;
        HasError = false;
        StatusText = Loc("Run.Compiling", "编译中…");
        ElapsedText = string.Empty;
        // 先记下这次跑的是哪份文本，再清结果：过期标记据此判断，顺序反了会闪一下 `*`。
        _ranCode = Code;
        // 上一次执行下发的 SQL 不能留到这一次：页签里显示的必须是本次结果。
        _executedSql = null;
        ClearResults();
        RaiseStalenessChanged();
        // 运行期间结果一块块到达：合并输出面板的全量重建，结束（或异常/取消）时刷一次。
        ForEachOutput(o => o.BeginResultsBatch());

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var document = ParseForEdit();
            // 执行选中：只换正文，文件头与引用沿用整篇；Program 由 ForSelection 内部降级为语句块。
            if (codeOverride is not null)
            {
                document = document.ForSelection(codeOverride);
            }

            if (_languageOverride is { } overridden)
            {
                // 用户显式选了语言：以它为准，文件头里的 #kind 让位。
                document.Header.SetKind(overridden);
            }

            // 有文件头（或正文自带头部）时直接用头里的种类；纯手写的新文档才按代码形态推断。
            var kind = _languageOverride
                ?? (document.HadHeader || _fileHeader is not null
                    ? document.Header.Kind
                    : QueryKindDetector.Detect(document));

            if (kind == QueryKind.Sql)
            {
                if (_connections is null || Connection is null)
                {
                    Add(new ErrorResult(
                        Loc("Results.Sql.Title", "SQL 查询"),
                        Loc("Results.Sql.NeedsConnection", "SQL 需要一个连接：请在工具栏「连接」里选择内置示例数据库（SQLite），或先新建一个连接。")));
                    HasError = true;
                    StatusText = Loc("Run.NeedsConnection", "需要连接");
                    return;
                }

                var sqlConnection = await _connections
                    .ResolveAsync(Connection, cancellation.Token)
                    .ConfigureAwait(true);
                StatusText = Loc("Run.Running", "运行中…");
                _session ??= _sessionFactory.Create(_executionOptions);
                await _session.StartAsync(cancellation.Token).ConfigureAwait(true);
                var sqlSummary = await _session
                    .ExecuteSqlAsync(QueryId, document.Code, sqlConnection, new ArcResultSink(this), cancellation.Token)
                    .ConfigureAwait(true);
                ApplySummary(sqlSummary);
                return;
            }

            var compileOptions = new CompileOptions
            {
                QueryDirectory = _executionOptions.WorkingDirectory ?? Environment.CurrentDirectory,
                // 不需要调试符号：前端还没有断点视图，写 PDB 只是拖慢冷启动。
                EmitPdb = false,
                Optimize = true,
                RuntimeVersion = Runtime.Version ?? document.Header.RuntimeVersion,
                // 文件头里的 NuGet 引用还原成程序集路径；没有引用时是空表，不影响原有行为。
                AdditionalReferences = HeaderReferences.Compose(
                    document.Header,
                    await RestoreNuGetAsync(cancellation.Token).ConfigureAwait(true)),
                EntryPoint = entryPoint,
            };

            var compiled = await _compiler
                .CompileAsync(document, compileOptions, cancellation.Token)
                .ConfigureAwait(true);

            if (!compiled.IsSuccess || compiled.Query is null)
            {
                AddDiagnostics(compiled.Diagnostics);
                HasError = true;
                StatusText = Loc("Run.CompileFailed", "编译失败");
                return;
            }

            // 检查页签要拿产物路径去反编译：这里记下来，而不是让界面自己去猜缓存目录。
            _compiledAssemblyPath = compiled.Query.AssemblyPath;
            StatusText = Loc("Run.Running", "运行中…");
            // C# 也允许挂连接：脚本里直接 ADO.NET 时，会话会用同一份连接串打开它。
            var queryConnection = _connections is not null && Connection is not null
                ? await _connections.ResolveAsync(Connection, cancellation.Token).ConfigureAwait(true)
                : null;
            // 会话要复用：每次运行新建一个会重新做宿主握手，连续调试时手感很差。
            _session ??= _sessionFactory.Create(_executionOptions);
            await _session.StartAsync(cancellation.Token).ConfigureAwait(true);

            // 反向通道：脚本里的 Focus / Eval 要落到本页签的结果区上（Arc 没有 DOM，见 ArcDocument.Controls.cs）。
            _session.AttachCommandHost(this);

            var summary = await _session
                .ExecuteAsync(QueryId, compiled.Query, new ArcResultSink(this), cancellation.Token, queryConnection)
                .ConfigureAwait(true);

            ApplySummary(summary);
        }
        catch (OperationCanceledException)
        {
            StatusText = Loc("Run.Cancelled", "已取消");
        }
        catch (Exception ex)
        {
            // 界面线程上的异常不能静默：宁可显示一条错误块，也不要「点了没反应」。
            Add(new ErrorResult(Loc("Run.Exception", "运行异常"), ex.Message));
            HasError = true;
            StatusText = Loc("Run.Failed", "运行失败");
        }
        finally
        {
            // 契约：RunAsync 返回时结果已全部写回。先排空结果泵，再做合并后的
            // 最后一次输出面板重建（否则排空后的块各自触发重建）。
            await DrainPendingChunksAsync().ConfigureAwait(true);
            ForEachOutput(o => o.EndResultsBatch());
            stopwatch.Stop();
            ElapsedText = $"{stopwatch.Elapsed.TotalMilliseconds:F0} ms";
            IsRunning = false;
            cancellation.Dispose();
            if (ReferenceEquals(_cancellation, cancellation))
            {
                _cancellation = null;
            }
        }
    }

}
