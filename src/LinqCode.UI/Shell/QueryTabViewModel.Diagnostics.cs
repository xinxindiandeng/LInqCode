using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Core.Queries;

namespace LinqCode.UI.Shell;

// 诊断视图：IL/原生检查、语法树与表达式树、SQL 捕获。
// 所有解析都在 Ensure*Async 的后台任务里做，getter 绝不现场解析（大脚本切页签会卡死 UI）。
public sealed partial class QueryTabViewModel
{
    public QueryInspection? Inspection => _inspection;

    public NativeInspectionResult? NativeInspection => _nativeInspection;

    public bool HasInspection => _inspection is { IsEmpty: false };

    /// <summary>
    /// 只读缓存：语法树的 Roslyn 解析放在 <see cref="EnsureSyntaxAsync"/> 的后台任务里，
    /// getter 绝不在绑定时同步解析（大脚本切页签会卡死 UI）。
    /// </summary>
    public string SyntaxText => _syntaxText ?? string.Empty;

    public SyntaxTreeSnapshot? SyntaxTree => _syntaxTree;

    public string ExpressionTreeText => _expressionTreeText;

    /// <summary>SQL 页签内容：SQL 查询直接显示代码，其它查询显示本次实际执行的语句。</summary>
    public string? SqlText => _document.Header.Kind == QueryKind.Sql ? Code : _executedSql;

    /// <summary>宿主把执行期间捕获到的 SQL 一次性推过来，重复内容不重复刷新。</summary>
    public void SetExecutedSql(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql) || string.Equals(_executedSql, sql, StringComparison.Ordinal))
        {
            return;
        }

        _executedSql = sql;
        OnPropertyChanged(nameof(SqlText));
    }

    /// <summary>最近一次编译成功的产物路径；检查页与「在 ILSpy 中查看」共用。</summary>
    public string? CompiledAssemblyPath => _compiledAssemblyPath;

    public void SetCompiledQuery(CompiledQuery query)
    {
        _compiledAssemblyPath = query.AssemblyPath;
        _inspection = null;
        _nativeInspection = null;
        _nativeLoading = false;
        OnPropertyChanged(nameof(Inspection));
        OnPropertyChanged(nameof(NativeInspection));
        OnPropertyChanged(nameof(HasInspection));
    }

    public async Task EnsureInspectionAsync(CancellationToken cancellationToken)
    {
        if (_inspection is not null || _inspectionService is null || _compiledAssemblyPath is null)
        {
            return;
        }

        var path = _compiledAssemblyPath;
        var inspection = await Task.Run(() => _inspectionService.Inspect(path), cancellationToken)
            .ConfigureAwait(true);
        if (!string.Equals(_compiledAssemblyPath, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _inspection = inspection;
        OnPropertyChanged(nameof(Inspection));
        OnPropertyChanged(nameof(HasInspection));
    }

    public async Task EnsureNativeInspectionAsync(CancellationToken cancellationToken)
    {
        if (_nativeInspection is not null || _nativeLoading
            || _inspectionService is null || _compiledAssemblyPath is null
            || _inspection is null || _inspection.IsEmpty)
        {
            return;
        }

        _nativeLoading = true;
        try
        {
            var tokens = _inspection.AllMethods.Select(method => method.MetadataToken).ToArray();
            var result = await _inspectionService
                .InspectNativeAsync(_compiledAssemblyPath, tokens, cancellationToken)
                .ConfigureAwait(true);
            _nativeInspection = result;
            OnPropertyChanged(nameof(NativeInspection));
        }
        finally
        {
            _nativeLoading = false;
        }
    }

    public Task EnsureSyntaxAsync(CancellationToken cancellationToken = default)
    {
        var code = Code;
        if (string.Equals(_syntaxCode, code, StringComparison.Ordinal) || _inspectionService is null)
        {
            return Task.CompletedTask;
        }

        // 单飞：并发切换页签时后来者等同一份解析，而不是直接拿着旧文本返回。
        if (_syntaxTask is { IsCompleted: false } existing)
        {
            return existing;
        }

        var revision = Revision;
        var kind = _document.Header.Kind;
        var service = _inspectionService;
        return _syntaxTask = EnsureSyntaxCoreAsync(service, code, revision, kind, cancellationToken);
    }

    private async Task EnsureSyntaxCoreAsync(
        IQueryInspectionService service,
        string code,
        int revision,
        QueryKind kind,
        CancellationToken cancellationToken)
    {
        try
        {
            var (text, tree, expression) = await Task.Run(
                () => (
                    service.DumpSyntax(code),
                    service.BuildSyntaxTree(code),
                    kind == QueryKind.Expression ? service.DumpExpression(code) : string.Empty),
                cancellationToken).ConfigureAwait(true);
            if (revision != Revision || !string.Equals(code, Code, StringComparison.Ordinal))
            {
                return;
            }

            _syntaxCode = code;
            _syntaxText = text;
            _syntaxTree = tree;
            _expressionTreeText = expression;
            OnPropertyChanged(nameof(SyntaxText));
            OnPropertyChanged(nameof(SyntaxTree));
            OnPropertyChanged(nameof(ExpressionTreeText));
        }
        catch (OperationCanceledException)
        {
            // 代码改了/页签关了：保留旧文本，下次切换会重新解析。
        }
        catch (Exception)
        {
            // 语法解析失败不该让页签切换变成"点了没反应"：保留旧文本。
        }
    }
}
