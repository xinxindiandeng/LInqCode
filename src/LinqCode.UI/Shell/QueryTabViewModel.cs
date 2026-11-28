using System.Collections.ObjectModel;
using System.IO;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Text;
using LinqCode.Localization;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Shell;

public sealed class QueryTabViewModel : ObservableObject
{
    private const string EditorIndent = "    ";

    private readonly ILocalizer _localizer;
    private readonly IQueryInspectionService? _inspectionService;
    private readonly string? _untitledName;
    private QueryDocument _document;
    private QueryDocument? _documentView;
    private string _code;
    private string? _filePath;
    private string _language;
    private RuntimeOption _runtime;
    private bool _isDirty;
    private bool _isRunning;
    private bool _isDebugging;
    private bool _hasDebugSession;
    private bool _hasShownResults;
    private bool _debugSessionRan;
    private int _executionLine;
    private int _navigationLine;
    private int _resultsNestingLevel = LinqCode.Core.Results.ResultNesting.ShowAll;
    private string _statusText = string.Empty;
    private long _elapsedMs;
    private bool _suppressDirty;
    private string? _compiledAssemblyPath;
    private QueryInspection? _inspection;
    private NativeInspectionResult? _nativeInspection;
    private string? _syntaxCode;
    private string? _syntaxText;
    private SyntaxTreeSnapshot? _syntaxTree;
    private string _expressionTreeText = string.Empty;
    private bool _nativeLoading;
    private Task? _syntaxTask;
    private bool _resultsPanelEnabled = true;
    private string? _executedSql;

    /// <summary>结果区分屏方式：每个标签各自一份（切标签换一套布局，与 Avalonia 端同口径）。</summary>
    private ResultsPaneLayout _resultsLayout = ResultsPaneLayout.Single;

    /// <summary>结果区是否全屏（压掉工具栏与编辑器，让结果吃满）。</summary>
    private bool _isResultsFullScreen;

    public QueryTabViewModel(
        QueryDocument document,
        string? filePath,
        ILocalizer localizer,
        string? untitledName = null,
        IQueryInspectionService? inspectionService = null)
    {
        _localizer = localizer;
        _inspectionService = inspectionService;
        _untitledName = untitledName;
        _document = document;
        _code = document.Code;
        _language = LabelFor(document.Header.Kind);
        _runtime = RuntimeLabelFor(document.Header.RuntimeVersion);
        _filePath = filePath;
        QueryId = Guid.NewGuid().ToString("N")[..8];
        Chunks.CollectionChanged += (_, _) => RaiseResultsState();
    }

    public string QueryId { get; }

    public static IReadOnlyList<string> LanguageOptions { get; } =
        ["C# Program", "C# Statement(s)", "C# Expression", "SQL"];

    public static IReadOnlyList<RuntimeOption> RuntimeOptions => RuntimeDetector.Options;

    public string Language
    {
        get => _language;
        set
        {
            if (!SetProperty(ref _language, value))
            {
                return;
            }

            var previous = _document.Header.Kind;
            var kind = KindFor(value);
            _document.Header.SetKind(kind);
            _syntaxCode = null;
            if (kind == QueryKind.Program && previous != QueryKind.Program)
            {
                Code = EnsureProgramEntry(Code);
            }

            // 语言切换只触发后台解析，不阻塞属性 setter（UI 线程）。
            _ = EnsureSyntaxAsync();
            OnPropertyChanged(nameof(Document));
            OnPropertyChanged(nameof(SqlText));
            OnPropertyChanged(nameof(IsFrameworkSelectorVisible));
            if (!_suppressDirty)
            {
                IsDirty = true;
            }
        }
    }

    public RuntimeOption Runtime
    {
        get => _runtime;
        set
        {
            value ??= RuntimeOptions[0];
            if (!SetProperty(ref _runtime, value))
            {
                return;
            }

            _document.Header.RuntimeVersion = value.Version;
            OnPropertyChanged(nameof(Document));
            if (!_suppressDirty)
            {
                IsDirty = true;
            }
        }
    }

    public bool HasResults =>
        _hasShownResults || Chunks.Count > 0 || IsRunning || IsDebugging || HasDebugSession;

    /// <summary>结果区一旦显示就保持到用户手动折叠，避免运行/调试结束后自动收起。</summary>
    public bool HasShownResults => _hasShownResults;

    /// <summary>
    /// 结果面板是否被隐藏（视图菜单 / 选项设置）。
    /// </summary>
    /// <remarks>
    /// 【为什么和 <see cref="HasResults"/> 分开】"有结果"是内容事实，"要不要看"是视图决定。
    /// 混成一个属性的话，隐藏面板会导致结果被当成不存在——再显示时内容已经丢了，
    /// 而且运行结束时的"自动展开"和用户的"我就是要它别弹"会互相打架。
    /// </remarks>
    public bool ResultsPanelEnabled
    {
        get => _resultsPanelEnabled;
        set
        {
            if (SetProperty(ref _resultsPanelEnabled, value))
            {
                OnPropertyChanged(nameof(IsResultsPanelShown));
            }
        }
    }

    /// <summary>结果面板此刻是否可见：有内容 **且** 没被隐藏。界面只认这一个。</summary>
    public bool IsResultsPanelShown => _resultsPanelEnabled && HasResults;

    /// <summary>结果区分屏方式。改它只通知界面重排行列，不碰结果数据。</summary>
    public ResultsPaneLayout ResultsLayout
    {
        get => _resultsLayout;
        set
        {
            if (SetProperty(ref _resultsLayout, value))
            {
                OnPropertyChanged(nameof(IsResultsSplit));
                OnPropertyChanged(nameof(IsResultsSplitVertically));
                OnPropertyChanged(nameof(IsResultsSplitHorizontally));
            }
        }
    }

    public bool IsResultsSplit => _resultsLayout.IsSplit();

    public bool IsResultsSplitVertically => _resultsLayout.IsVertical();

    public bool IsResultsSplitHorizontally => _resultsLayout == ResultsPaneLayout.SplitHorizontal;

    /// <summary>结果区全屏。与分屏正交：全屏状态下仍可分屏，两块一起占满。</summary>
    public bool IsResultsFullScreen
    {
        get => _isResultsFullScreen;
        set
        {
            if (SetProperty(ref _isResultsFullScreen, value))
            {
                OnPropertyChanged(nameof(IsToolbarRowVisible));
                OnPropertyChanged(nameof(IsEditorRowVisible));
            }
        }
    }

    /// <summary>全屏时工具栏与编辑器要一起藏掉；行高由转换器按这两个开关算。</summary>
    public bool IsToolbarRowVisible => !_isResultsFullScreen;

    public bool IsEditorRowVisible => !_isResultsFullScreen;

    /// <summary>本次调试是否真正启动过会话；用于区分“启动失败”和“运行后结束”。</summary>
    public bool DebugSessionRan
    {
        get => _debugSessionRan;
        set => SetProperty(ref _debugSessionRan, value);
    }

    public ObservableCollection<ResultChunk> Chunks { get; } = new();

    /// <summary>
    /// 结果区嵌套折叠层级：-1 = 全部展开，0-4 = 超过该层的表格折成 <c>类型 {n}</c>。
    /// </summary>
    /// <remarks>
    /// 挂在标签上而不是全局：两个标签各看各的结果，一个折了不该把另一个也折了 ——
    /// 与 Arc 端把层级记在文档上同一口径。折叠本身由内核 <c>ResultNesting</c> 做。
    /// </remarks>
    public int ResultsNestingLevel
    {
        get => _resultsNestingLevel;
        set => SetProperty(ref _resultsNestingLevel, LinqCode.Core.Results.ResultNesting.Clamp(value));
    }

    public ObservableCollection<int> Breakpoints { get; } = new();

    public BulkObservableCollection<int> VerifiedBreakpoints { get; } = new();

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

    /// <summary>
    /// 工具栏的“.NET”版本选择是否可见：SQL 查询由数据库驱动执行，不经过 Roslyn 编译。
    /// </summary>
    /// <remarks>
    /// 参考实现（LINQPad）在 .sql 查询里同样隐藏语言/框架下拉：留着它等于给用户一个
    /// "选了也没用"的开关，而这比直接不显示更容易让人误以为编译参数没生效。
    /// </remarks>
    public bool IsFrameworkSelectorVisible => _document.Header.Kind != QueryKind.Sql;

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

    public int Revision { get; private set; }

    public string Code
    {
        get => _code;
        set
        {
            if (!SetProperty(ref _code, value))
            {
                return;
            }

            Revision++;
            _documentView = null;
            OnPropertyChanged(nameof(Document));
            OnPropertyChanged(nameof(SqlText));
            _syntaxCode = null;
            if (!_suppressDirty)
            {
                IsDirty = true;
                CodeEdited?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string? FilePath
    {
        get => _filePath;
        private set
        {
            if (SetProperty(ref _filePath, value))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public string Title
    {
        get
        {
            if (string.IsNullOrEmpty(FilePath))
            {
                return (_untitledName ?? _localizer["App.Untitled"]) + (IsDirty ? " *" : string.Empty);
            }

            return Path.GetFileName(FilePath) + (IsDirty ? " *" : string.Empty);
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    /// <summary>热重载：只对已经运行过的查询自动重跑。</summary>
    public bool HasRun { get; set; }

    /// <summary>编辑器内容发生变化；用于热重载自动重跑。</summary>
    public event EventHandler? CodeEdited;

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (SetProperty(ref _isRunning, value))
            {
                RaiseResultsState();
            }
        }
    }

    public bool IsDebugging
    {
        get => _isDebugging;
        set
        {
            if (SetProperty(ref _isDebugging, value))
            {
                RaiseResultsState();
            }
        }
    }

    /// <summary>调试会话结束后保留结果区，让用户还能看到调试输出与最终状态。</summary>
    public bool HasDebugSession
    {
        get => _hasDebugSession;
        set
        {
            if (SetProperty(ref _hasDebugSession, value))
            {
                RaiseResultsState();
            }
        }
    }

    public int ExecutionLine
    {
        get => _executionLine;
        set
        {
            if (SetProperty(ref _executionLine, value))
            {
                OnPropertyChanged(nameof(HasExecutionPoint));
            }
        }
    }

    /// <summary>当前是否有暂停行（调试菜单「跳到执行点」据此置灰）。</summary>
    public bool HasExecutionPoint => ExecutionLine > 0;

    /// <summary>
    /// 本脚本是否启用「我的扩展库」（头部 <c>DisableMyExtensions</c> 的取反）。
    /// 与其它头部字段一样先改文档、保存时才写进 .linq，所以这里只置脏不重编译。
    /// </summary>
    public bool MyExtensionsEnabled
    {
        get => !_document.Header.DisableMyExtensions;
        set
        {
            if (value == MyExtensionsEnabled)
            {
                return;
            }

            EditHeader(header => header.DisableMyExtensions = !value);
            OnPropertyChanged();
        }
    }

    /// <summary>编辑器导航目标行（双击调用栈帧时写入），仅用于滚动/定位光标，不表示暂停位置。</summary>
    public int NavigationLine
    {
        get => _navigationLine;
        set => SetProperty(ref _navigationLine, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public long ElapsedMs
    {
        get => _elapsedMs;
        set => SetProperty(ref _elapsedMs, value);
    }

    /// <summary>当前代码 + 头部组成的文档快照；按代码版本缓存，避免每次读取都分配。</summary>
    public QueryDocument Document => _documentView ??= _document.WithCode(Code);

    /// <summary>安装 NuGet 引用；同名旧版本会先被替换。</summary>
    public void AddNuGetReference(string id, string? version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var normalized = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        var existing = _document.Header.NuGetReferences
            .FirstOrDefault(reference => string.Equals(reference.Id, id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (string.Equals(existing.Version, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _document.Header.NuGetReferences.Remove(existing);
        }

        _document.Header.NuGetReferences.Add(new NuGetReference(id, normalized));
        OnPropertyChanged(nameof(Document));
        IsDirty = true;
    }

    /// <summary>移除指定的 NuGet 引用，返回是否确实移除了。</summary>
    public bool RemoveNuGetReference(string id)
    {
        var removed = _document.Header.NuGetReferences
            .RemoveAll(reference => string.Equals(reference.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return false;
        }

        OnPropertyChanged(nameof(Document));
        IsDirty = true;
        return true;
    }

    /// <summary>文件头里的程序集引用（对话框与「引用」入口共用）。</summary>
    public IReadOnlyList<string> AssemblyReferences => _document.Header.References;

    /// <summary>文件头里额外导入的命名空间。</summary>
    public IReadOnlyList<string> Namespaces => _document.Header.Namespaces;

    /// <summary>文件头里排除的命名空间。</summary>
    public IReadOnlyList<string> RemovedNamespaces => _document.Header.RemoveNamespaces;

    /// <summary>
    /// 改写文件头（引用与属性对话框的落盘口）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="AddNuGetReference"/> 同一套收尾：改变的是「文档」，不是编辑器里的文本，
    /// 所以要显式通知 <see cref="Document"/> 并置脏 —— 头部在实际保存时才写进 .linq。
    /// </remarks>
    public void EditHeader(Action<QueryHeader> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);

        edit(_document.Header);
        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(AssemblyReferences));
        OnPropertyChanged(nameof(Namespaces));
        OnPropertyChanged(nameof(RemovedNamespaces));
        IsDirty = true;
    }

    public void ReplaceDocument(QueryDocument document, string? filePath)
    {
        _document = document;
        _documentView = null;
        _language = LabelFor(document.Header.Kind);
        _runtime = RuntimeLabelFor(document.Header.RuntimeVersion);
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(Runtime));
        OnPropertyChanged(nameof(SqlText));
        OnPropertyChanged(nameof(IsFrameworkSelectorVisible));
        _suppressDirty = true;
        Code = document.Code;
        _suppressDirty = false;
        FilePath = filePath;
        IsDirty = false;
        ClearResults();
        HideResults();
    }

    public void MarkSaved()
    {
        IsDirty = false;
    }

    public void MarkDirty()
    {
        IsDirty = true;
    }

    public void AddChunk(ResultChunk chunk)
    {
        EnsureResultsVisible();
        Chunks.Add(chunk);
    }

    /// <summary>显式显示结果区；之后只有用户手动折叠才会隐藏。</summary>
    public void EnsureResultsVisible()
    {
        if (_hasShownResults)
        {
            return;
        }

        _hasShownResults = true;
        OnPropertyChanged(nameof(HasShownResults));
        RaiseResultsState();
    }

    public void ClearResults()
    {
        Chunks.Clear();
        VerifiedBreakpoints.ClearAll();
        _executedSql = null;
        OnPropertyChanged(nameof(SqlText));
        ExecutionLine = 0;
        ElapsedMs = 0;
        StatusText = string.Empty;
        _compiledAssemblyPath = null;
        _inspection = null;
        _nativeInspection = null;
        _syntaxCode = null;
        _syntaxTree = null;
        HasDebugSession = false;
        OnPropertyChanged(nameof(Inspection));
        OnPropertyChanged(nameof(NativeInspection));
        OnPropertyChanged(nameof(HasInspection));
        OnPropertyChanged(nameof(SyntaxText));
        OnPropertyChanged(nameof(SyntaxTree));
        OnPropertyChanged(nameof(ExpressionTreeText));
    }

    /// <summary>切换到另一份文档时重置结果区，等下一次运行再显示。</summary>
    private void HideResults()
    {
        _hasShownResults = false;
        HasDebugSession = false;
        OnPropertyChanged(nameof(HasShownResults));
        RaiseResultsState();
    }

    /// <summary>结果面板的可见性由两个输入合成，改任一个都要同时通知两个属性，否则界面会停在旧状态。</summary>
    private void RaiseResultsState()
    {
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(IsResultsPanelShown));
    }

    private static string LabelFor(QueryKind kind) =>
        kind switch
        {
            QueryKind.Statements => "C# Statement(s)",
            QueryKind.Program => "C# Program",
            QueryKind.Sql => "SQL",
            _ => "C# Expression",
        };

    private static QueryKind KindFor(string? label) =>
        label switch
        {
            "C# Statement(s)" or "C# Statements" => QueryKind.Statements,
            "C# Program" => QueryKind.Program,
            "SQL" => QueryKind.Sql,
            _ => QueryKind.Expression,
        };

    /// <summary>切到 Program 模式时，给还没有入口的文档补一份可编辑的 <c>Main</c> 骨架。</summary>
    /// <remarks>
    /// 【为什么放在 ViewModel】语言下拉是编辑态操作：切到 Program 后用户第一件事就是往里写代码，
    /// 编辑器里没有 <c>Main</c> 只会得到"编译成功却找不到入口"的报错。参考实现（LINQPad）切换语言时
    /// 同样会插入入口；demo 里的模板带英文注释，这里只插入代码骨架。
    /// 【边界】已有 Main 不重复插；纯表达式原样保留（Program 模式下 WrapperGenerator 仍按表达式求值）；
    /// 语句包进 Main；看起来是成员/类型声明的代码把骨架放在前面，避免把类型塞进方法体这种必失败改法。
    /// </remarks>
    private static string EnsureProgramEntry(string code)
    {
        if (QueryKindDetector.HasMainMethod(code))
        {
            return code;
        }

        // 含 await 的代码必须包进 async 方法，否则切到 Program 模式后包出来的
        // 普通 void Main 会触发 CS4033（示例三就是这种写法）。
        var signature = CodeText.ContainsAwait(code) ? "async Task Main()" : "void Main()";
        var skeleton = signature + Environment.NewLine
            + "{" + Environment.NewLine
            + EditorIndent + Environment.NewLine
            + "}" + Environment.NewLine;

        if (string.IsNullOrWhiteSpace(code))
        {
            return skeleton;
        }

        // 没有分号也没有花括号的代码按表达式对待：Program 模式本身就能直接求值，不需要入口。
        if (!code.Contains(';') && !code.Contains('{'))
        {
            return code;
        }

        var (directives, body) = SplitDirectives(code);
        if (LooksLikeMember(body))
        {
            return directives + skeleton + Environment.NewLine + body.TrimStart();
        }

        var indented = string.Join(
            Environment.NewLine,
            body.TrimEnd().Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Select(line => line.Length == 0 ? line : EditorIndent + line));

        return directives
            + signature + Environment.NewLine
            + "{" + Environment.NewLine
            + indented + Environment.NewLine
            + "}" + Environment.NewLine;
    }

    /// <summary>文件头的 using 指令必须留在 Main 外面，方法体内不允许 using 指令。</summary>
    private static (string Directives, string Body) SplitDirectives(string code)
    {
        var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var index = 0;
        for (; index < lines.Length; index++)
        {
            var trimmed = lines[index].Trim();
            if (trimmed.Length == 0 || IsUsingDirective(trimmed) || IsFileDirective(trimmed))
            {
                continue;
            }

            break;
        }

        if (index == 0)
        {
            return (string.Empty, code);
        }

        var directives = string.Join(Environment.NewLine, lines[..index]).TrimEnd();
        var body = string.Join(Environment.NewLine, lines[index..]);
        return (directives + Environment.NewLine + Environment.NewLine, body);
    }

    /// <summary>shebang / #: 文件头指令不属于语句，必须留在 Main 外面。</summary>
    private static bool IsFileDirective(string line) =>
        line.StartsWith("#!", StringComparison.Ordinal) || line.StartsWith("#:", StringComparison.Ordinal);

    private static bool IsUsingDirective(string line)
    {
        if (!line.StartsWith("using ", StringComparison.Ordinal))
        {
            return false;
        }

        var rest = line["using ".Length..].TrimStart();
        // using var x = ...; 与 using (...) 是语句，不是 using 指令。
        return !rest.StartsWith("var ", StringComparison.Ordinal) && !rest.StartsWith('(');
    }

    private static bool LooksLikeMember(string body) => CodeText.ContainsMemberDeclaration(body);

    private static RuntimeOption RuntimeLabelFor(string? version)
    {
        var options = RuntimeOptions;
        if (string.IsNullOrWhiteSpace(version))
        {
            return options[0];
        }

        var trimmed = version.Trim();
        var segments = trimmed.Split('.');
        var key = segments.Length >= 2 ? $"{segments[0]}.{segments[1]}" : trimmed;
        return options.FirstOrDefault(option => string.Equals(option.Version, key, StringComparison.Ordinal))
            ?? options[0];
    }

    /// <summary>把工具栏连接选择写回头部；null 表示当前查询不使用连接。</summary>
    public void SetHeaderConnection(string? id, string? displayName)
    {
        var existing = _document.Header.Connection;
        if (id is null && displayName is null)
        {
            if (existing is null)
            {
                return;
            }

            _document.Header.Connection = null;
        }
        else if (existing is not null
                 && string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase)
                 && string.Equals(existing.DisplayName, displayName, StringComparison.Ordinal))
        {
            return;
        }
        else if (existing is not null && string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase))
        {
            existing.DisplayName = displayName;
        }
        else
        {
            _document.Header.Connection = new ConnectionHeader
            {
                Id = id,
                DisplayName = displayName,
            };
        }

        OnPropertyChanged(nameof(Document));
        if (!_suppressDirty)
        {
            IsDirty = true;
        }
    }
}
