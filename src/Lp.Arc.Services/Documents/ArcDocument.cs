using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Text.Json;
using Lp.Abstractions.Collections;
using Lp.Abstractions.Connections;
using Lp.Abstractions.Debugging;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Inspection;
using Lp.Abstractions.NuGet;
using Lp.Abstractions.Results;
using Lp.Abstractions.Semantic;
using Lp.Arc.Localization;
using Lp.Arc.Services.Ai;
using Lp.Arc.Services.Connections;
using Lp.Arc.Services.Debugging;
using Lp.Arc.Services.Mvvm;
using Lp.Arc.Services.Output;
using Lp.Arc.Services.Results;
using Lp.Core.Queries;

namespace Lp.Arc.Services.Documents;

/// <summary>
/// 一个查询文档：编辑器文本、语言/运行时选择、运行/取消、结果块列表。
/// </summary>
/// <remarks>
/// 这个类只跟功能层契约打交道（<see cref="IQueryCompiler"/> / <see cref="IQuerySession"/>），
/// 没有任何界面类型，所以离屏验收与单元测试都能直接构造它；界面上它是标签条与面板的 DataContext。
/// 跨线程回写统一走 <c>_post</c>：会话在后台线程产生结果块，集合的修改必须回到界面线程。
/// <para>
/// 它不在 WPF 的视图模型体系里：两个前端共用同一份「文档」语义，只各自负责画。
/// </para>
/// </remarks>
public sealed class ArcDocument : ObservableObject
{
    /// <summary>开箱即用的示例：有筛选、有投影，能同时演示表格与标量两种结果。</summary>
    public const string SampleCode = """
        // F5 运行；结果会出现在下方。
        var orders = new[]
        {
            new { Id = 1, Customer = "北岸书店", Amount = 1280m, City = "杭州" },
            new { Id = 2, Customer = "回声设计", Amount = 640m, City = "上海" },
            new { Id = 3, Customer = "远山咖啡", Amount = 2180m, City = "成都" },
            new { Id = 4, Customer = "微光影像", Amount = 320m, City = "杭州" },
        };

        orders
            .Where(order => order.Amount >= 500m)
            .OrderByDescending(order => order.Amount)
            .Select(order => new { order.Customer, order.City, order.Amount })
            .Dump();

        orders.Sum(order => order.Amount).Dump("总额");
        """;

    /// <summary>新建标签的默认名字；<see cref="ArcDocumentHost"/> 会带序号覆盖它。</summary>
    public const string DefaultTitle = "Query1.linq";

    /// <summary>新建标签的初始文本：给一行提示，避免一开就是空白。</summary>
    public const string BlankCode = """
        // 写查询，然后按 F5 运行。
        // Ctrl+T 新建标签，Ctrl+W 关闭当前标签。

        """;

    /// <summary>工具栏语言下拉，与 WPF 版保持同一组标签，两个前端的操作记忆可以互通。</summary>
    public static IReadOnlyList<string> LanguageOptions { get; } =
        ["C# Statement(s)", "C# Program", "C# Expression", "SQL"];

    private readonly IQueryCompiler _compiler;
    private readonly IQuerySessionFactory _sessionFactory;
    private readonly ExecutionOptions _executionOptions;
    private readonly Action<Action> _post;
    private readonly Func<ArcDocument, Task>? _onClose;
    private readonly ArcConnectionService? _connections;
    private readonly IPackageRestorer? _restorer;
    private readonly ISemanticService? _semantic;
    private static readonly ObservableCollection<ArcConnection> NoConnections = new();

    /// <summary>已还原的 NuGet 程序集路径：编译器与语义快照共用同一份。</summary>
    private IReadOnlyList<string> _restoredReferences = [];

    /// <summary>上面那组路径对应的引用签名；引用一变就必须重新还原。</summary>
    private string? _restoredKey;

    /// <summary>还原结果的写锁：运行/调试/语义预加载可能同时触发还原。</summary>
    private readonly object _restoreLock = new();

    /// <summary>调试源码文件名：每个文档固定一份，PDB 行号与编辑器一一对应。</summary>
    private readonly string _debugId = Guid.NewGuid().ToString("N");

    private IQuerySession? _session;
    private CancellationTokenSource? _cancellation;
    private string _code;
    private string _title;
    private string? _filePath;
    private bool _isDirty;
    private bool _suppressDirty;
    private bool _isDebugging;
    private int _executionLine;
    private int _navigationLine;

    /// <summary>最近一次成功编译的产物路径。检查页签要拿它反编译，跑一次就要记住。</summary>
    private string? _compiledAssemblyPath;

    /// <summary>本次执行实际下发的 SQL（只有走数据库驱动的查询才有，由会话侧回填）。</summary>
    private string? _executedSql;

    /// <summary>上一次运行时的文本快照：跟当前文本不一致就说明结果已经过期。</summary>
    private string _ranCode = string.Empty;
    private string _statusText = Loc("Status.Ready", "就绪");
    private string _elapsedText = string.Empty;
    private string _caretText = ArcLocalizationHub.Current?.Format("Editor.Status.LineColumn", 1, 1) ?? "行 1，列 1";
    private bool _isRunning;
    private bool _isSelected;
    private bool _hasError;
    private int _revision;
    private string _language = LanguageOptions[0];
    private ArcConnection? _connection;

    /// <summary>用户在语言下拉里显式选过的类型；为空表示「按文件头 + 自动检测」。</summary>
    private QueryKind? _languageOverride;

    /// <summary>打开文件时的原始头部：编辑器只显示代码正文，落盘/判定种类时用它拼回。</summary>
    private QueryHeader? _fileHeader;

    /// <summary>按文本检测出的种类缓存，配套 <see cref="Revision"/>；见 <see cref="DetectKind"/>。</summary>
    private QueryKind? _detectedKind;
    private int _detectedKindRevision = -1;
    private RuntimeOption _runtime = RuntimeCatalog.Options[0];

    private static readonly JsonSerializerOptions DebugRequestJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public ArcDocument(
        IQueryCompiler compiler,
        IQuerySessionFactory sessionFactory,
        ExecutionOptions executionOptions,
        Action<Action>? post = null,
        string title = DefaultTitle,
        string? code = null,
        Action<ArcDocument>? onSelect = null,
        Func<ArcDocument, Task>? onClose = null,
        ArcShellSettings? settings = null,
        IQueryInspectionService? inspection = null,
        IDebugSessionFactory? debugFactory = null,
        ArcConnectionService? connections = null,
        Func<ArcDocument, ArcAiPanelModel>? aiFactory = null,
        IPackageRestorer? restorer = null,
        ISemanticService? semantic = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        ArgumentNullException.ThrowIfNull(executionOptions);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        _compiler = compiler;
        _sessionFactory = sessionFactory;
        _executionOptions = executionOptions;
        _onClose = onClose;
        _connections = connections;
        _restorer = restorer;
        _semantic = semantic;
        _code = code ?? SampleCode;
        _title = title;
        Settings = settings ?? new ArcShellSettings();

        // 服务层不认识 Avalonia 的 Dispatcher：界面模式下由组合根把「切到界面线程」注入进来，
        // 离屏/单测里没有消息循环，默认就是同步执行。
        _post = post ?? (action => action());

        // 输出面板是文档的一部分（每个标签各自一份结果区），所以在这里建。
        // 检查服务可以为空：那样表达式/语法/检查三个页签会明说「未接入」，而不是给个空白页。
        Output = new OutputPanelModel(this, inspection);
        if (aiFactory is not null)
        {
            Output.AttachAi(aiFactory(this));
        }

        // 调试器与输出区同一层级：断点/执行行是编辑器上的标记，调用栈/变量是输出面板的「调试」页。
        Debug = new ArcDebugController(debugFactory, _post);
        Breakpoints.CollectionChanged += OnBreakpointsCollectionChanged;
        Debug.PropertyChanged += OnDebugPropertyChanged;

        RunCommand = new RelayCommand(RunAsync, () => !IsRunning && !Debug.IsActive);
        CancelCommand = new RelayCommand(CancelAsync, () => IsRunning);
        SelectCommand = new RelayCommand(() => onSelect?.Invoke(this), () => onSelect is not null);
        CloseCommand = new RelayCommand(CloseAsync);
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    /// <summary>标签名（如 <c>Query2.linq</c> 或打开的文件名）；保存/打开后由文档自己更新。</summary>
    public string Title
    {
        get => _title;
        private set
        {
            if (SetProperty(ref _title, value))
            {
                RaisePropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    /// <summary>磁盘上的绝对路径；从未保存过的新建文档为 null。</summary>
    public string? FilePath
    {
        get => _filePath;
        private set
        {
            if (SetProperty(ref _filePath, value))
            {
                RaisePropertyChanged(nameof(HasFilePath));
            }
        }
    }

    public bool HasFilePath => _filePath is not null;

    /// <summary>文本自上次保存后是否变过。新建文档初始为 false（还没写盘，但没有可丢的改动）。</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value))
            {
                RaisePropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    /// <summary>输出面板（页签、结果集、分页、检查/语法视图）。界面把结果区整块绑给它。</summary>
    public OutputPanelModel Output { get; }

    /// <summary>调试面板模型（状态、断点、调用栈、变量、适配器输出）。</summary>
    public ArcDebugController Debug { get; }

    /// <summary>用户断点行号（1 基），始终升序；编辑器边栏与 F9 都改这个集合。</summary>
    public ObservableCollection<int> Breakpoints { get; } = new();

    /// <summary>当前调试会话验证通过的断点行号；边栏据此画实心点。</summary>
    /// <remarks>由会话侧整体替换（见 <see cref="BulkObservableCollection{T}.ReplaceAll"/>），编辑器订阅的集合实例不变。</remarks>
    public BulkObservableCollection<int> VerifiedBreakpoints { get; } = new();

    public bool HasBreakpoints => Breakpoints.Count > 0;

    /// <summary>本标签是否正在调试（由调试器会话驱动）。</summary>
    public bool IsDebugging
    {
        get => _isDebugging;
        internal set => SetProperty(ref _isDebugging, value);
    }

    /// <summary>当前暂停行（1 基，0 表示没有）：编辑器背景高亮它。</summary>
    public int ExecutionLine
    {
        get => _executionLine;
        set => SetProperty(ref _executionLine, value);
    }

    /// <summary>要求编辑器跳到某行（双击调用栈/断点用）；同一行重复请求也要触发。</summary>
    public int NavigationLine
    {
        get => _navigationLine;
        private set => SetProperty(ref _navigationLine, value);
    }

    public void RequestNavigation(int line)
    {
        NavigationLine = 0;
        NavigationLine = line;
    }

    /// <summary>切换断点：再点一次同一行就移除。</summary>
    public void ToggleBreakpoint(int line)
    {
        if (line < 1)
        {
            return;
        }

        if (!Breakpoints.Remove(line))
        {
            // 保持升序，调试面板与边栏的视觉顺序才稳定。
            var index = 0;
            while (index < Breakpoints.Count && Breakpoints[index] < line)
            {
                index++;
            }

            Breakpoints.Insert(index, line);
        }
    }

    public void RemoveBreakpoint(int line) => Breakpoints.Remove(line);

    private void OnBreakpointsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RaisePropertyChanged(nameof(HasBreakpoints));
        Debug.OnBreakpointsChanged(this);
    }

    private void OnDebugPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ArcDebugController.IsActive))
        {
            return;
        }

        // 调试状态也反映到全局状态栏：输出区折叠时用户仍能看到「调试中 / 已停止」。
        RunCommand.RaiseCanExecuteChanged();
        if (Debug.IsActive)
        {
            StatusText = Loc("Debug.Running", "调试中…");
        }
        else if (IsDebugging)
        {
            StatusText = Loc("Debug.Finished", "调试结束");
        }
    }

    /// <summary>最近一次成功编译的产物路径；没有产物时为 null。</summary>
    public string? CompiledAssemblyPath => _compiledAssemblyPath;

    /// <summary>本次执行实际下发的 SQL；只有数据库驱动的查询会填。</summary>
    public string? ExecutedSql => _executedSql;

    /// <summary>当前语言种类（下拉覆盖优先，其次按文件头 + 文本检测）。</summary>
    /// <remarks>
    /// 文本检测要解析头部 + 跑三条全量正则；编辑器每次击键都会读 <see cref="Kind"/>
    /// （补全/诊断/高亮都靠它），所以按 <see cref="Revision"/> 缓存检测结果。
    /// 下拉覆盖与文件头本身是字段读取，不参与缓存。
    /// </remarks>
    public QueryKind Kind => _languageOverride ?? _fileHeader?.Kind ?? DetectKind();

    private QueryKind DetectKind()
    {
        var revision = _revision;
        if (_detectedKind is { } cached && _detectedKindRevision == revision)
        {
            return cached;
        }

        var kind = QueryKindDetector.Detect(QueryDocument.Parse(Code));
        _detectedKind = kind;
        _detectedKindRevision = revision;
        return kind;
    }

    public bool IsSqlQuery => Kind == QueryKind.Sql;

    public bool IsExpressionQuery => Kind == QueryKind.Expression;

    /// <summary>壳层开关（换行/热重载/深色）：所有文档共用一份，界面直接绑它。</summary>
    public ArcShellSettings Settings { get; }

    /// <summary>是否为当前选中的标签。标签条用它画选中态，面板栈用它决定显示哪一个。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>上一次运行是否以失败收场；标签上的状态点据此变红。</summary>
    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    /// <summary>文本修订号：每次代码变化加一，供 AI 的内联修改校验基线。</summary>
    public int Revision => _revision;

    /// <summary>
    /// 结果是否与当前文本对不上（跑过、之后又改了代码）。
    /// </summary>
    /// <remarks>
    /// 没有保存概念，所以「脏」只能相对最近一次运行来判：把过期标出来，
    /// 免得看到旧结果却以为是眼前这段代码跑出来的。
    /// </remarks>
    public bool IsStale => HasResults && !string.Equals(Code, _ranCode, StringComparison.Ordinal);

    /// <summary>标签条上显示的名字：有未保存改动或结果过期时带一个 <c>*</c>。</summary>
    public string DisplayTitle => IsDirty || IsStale ? $"{Title} *" : Title;

    public string Code
    {
        get => _code;        set
        {
            if (!SetProperty(ref _code, value))
            {
                return;
            }

            if (!_suppressDirty)
            {
                IsDirty = true;
            }

            _revision++;
            RaisePropertyChanged(nameof(Revision));
            RaiseStalenessChanged();
        }
    }

    /// <summary>从磁盘载入：路径与标题一起换掉，文本赋值不算用户改动，脏标记清零。</summary>
    /// <param name="fileHeader">文件原有头部；编辑器只显示正文，保存时用它拼回头部。</param>
    public void LoadFile(string path, string code, QueryHeader? fileHeader = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(code);

        _fileHeader = fileHeader;
        FilePath = Path.GetFullPath(path);
        Title = Path.GetFileName(FilePath);
        _suppressDirty = true;
        try
        {
            Code = code;
        }
        finally
        {
            _suppressDirty = false;
        }

        IsDirty = false;
    }

    /// <summary>保存成功后把标题/路径对齐磁盘，并清掉脏标记。</summary>
    public void MarkSaved(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = Path.GetFullPath(path);
        Title = Path.GetFileName(FilePath);
        IsDirty = false;
    }

    /// <summary>文件在磁盘上改名后只换路径与标题；未保存的改动仍然算脏。</summary>
    public void MarkRenamed(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = Path.GetFullPath(path);
        Title = Path.GetFileName(FilePath);
    }

    /// <summary>工具栏语言下拉的选项（供 XAML 直接绑）。</summary>
    public IReadOnlyList<string> Languages => LanguageOptions;

    /// <summary>工具栏运行时下拉的选项（本机已安装的 .NET，含 Auto）。</summary>
    public IReadOnlyList<RuntimeOption> Runtimes => RuntimeCatalog.Options;

    /// <summary>工具栏连接下拉的选项：所有连接共用同一份仓库。</summary>
    public ObservableCollection<ArcConnection> Connections => _connections?.Connections ?? NoConnections;

    /// <summary>连接管理能力；离屏构造的文档可以为空（界面据此隐藏连接控件）。</summary>
    public ArcConnectionService? ConnectionService => _connections;

    /// <summary>
    /// 当前标签使用的连接。SQL 查询必须有它；C# 查询选了它就会把连接交给会话，
    /// 供 <c>Dapper</c> / ADO.NET 等代码在运行时取用。
    /// </summary>
    public ArcConnection? Connection
    {
        get => _connection;
        set
        {
            if (!SetProperty(ref _connection, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(ConnectionDisplay));
        }
    }

    public string ConnectionDisplay => Connection?.Name ?? Loc("Schema.NoConnection", "未选择连接");

    /// <summary>NuGet 还原能力；离屏构造的文档可以为空（界面据此隐藏管理器）。</summary>
    public IPackageRestorer? PackageRestorer => _restorer;

    /// <summary>语法/语义服务；界面建语义编辑器时从这里取，文档本身不调用它。</summary>
    public ISemanticService? SemanticService => _semantic;

    /// <summary>文件头里的 NuGet 引用；头部暂时写坏时返回空表，不让读取动作抛异常。</summary>
    public IReadOnlyList<NuGetReference> NuGetReferences => ParseForEdit().Header.NuGetReferences;

    /// <summary>已还原的程序集路径（语义快照与编译器共用）。</summary>
    public IReadOnlyList<string> RestoredReferences => _restoredReferences;

    /// <summary>引用还原完成。语义层据此补算诊断与补全。</summary>
    public event EventHandler? ReferencesRestored;

    /// <summary>
    /// 在文件头里登记一个 NuGet 引用（同 Id 覆盖版本）。
    /// </summary>
    /// <remarks>
    /// 首次安装会在文本顶部生成 XML 头部；File-Based App 的 <c>#:</c> 指令行留在正文里，
    /// 编译器与语义服务都会先把它们剥成等长空格，因此不会重复生效。
    /// </remarks>
    public void AddNuGetReference(string id, string? version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var document = ParseForEdit();
        var references = document.Header.NuGetReferences;
        var reference = new NuGetReference(id, string.IsNullOrWhiteSpace(version) ? null : version);
        var index = references.FindIndex(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            references[index] = reference;
        }
        else
        {
            references.Add(reference);
        }

        WriteHeader(document);
    }

    /// <summary>从文件头移除一个 NuGet 引用（按 Id，忽略大小写）。</summary>
    public void RemoveNuGetReference(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var document = ParseForEdit();
        var removed = document.Header.NuGetReferences.RemoveAll(
            reference => string.Equals(reference.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return;
        }

        WriteHeader(document);
    }

    /// <summary>
    /// 还原当前头部里的 NuGet 引用，返回可交给编译器的程序集路径。
    /// </summary>
    /// <remarks>命中缓存时只读目录，不联网；引用没变时直接复用上一次的结果。</remarks>
    public async Task<IReadOnlyList<string>> RestoreNuGetAsync(CancellationToken cancellationToken = default)
    {
        var references = NuGetReferences;
        var key = string.Join("|", references.Select(reference => reference.ToString()));
        if (TryGetRestored(key, out var restored))
        {
            return restored;
        }

        if (references.Count == 0)
        {
            ApplyRestored(key, []);
            return _restoredReferences;
        }

        if (_restorer is null)
        {
            throw new InvalidOperationException(Loc("Documents.NoNuGetRestorer", "当前组合根没有配置 NuGet 还原器。"));
        }

        var packages = references
            .Select(reference => new PackageRef(reference.Id, reference.Version ?? string.Empty))
            .ToArray();
        return ApplyRestored(
            key,
            await _restorer.RestoreAsync(packages, cancellationToken).ConfigureAwait(true));
    }

    /// <summary>
    /// 语义服务用的快照：正文取完整编辑器文本（XML 头部是合法注释，偏移与编辑器一致），
    /// 并带上当前的语言模式与已还原的程序集。
    /// </summary>
    public DocumentSnapshot CreateSnapshot()
    {
        var document = ParseForEdit();
        if (_languageOverride is { } overridden)
        {
            document.Header.SetKind(overridden);
        }

        return new DocumentSnapshot(
            document.WithCode(Code),
            new CompileOptions
            {
                QueryDirectory = _executionOptions.WorkingDirectory ?? Environment.CurrentDirectory,
                RuntimeVersion = Runtime.Version ?? document.Header.RuntimeVersion,
                AdditionalReferences = _restoredReferences,
            });
    }

    /// <summary>成对读取已还原结果：避免读到「新 key + 旧 paths」的半更新状态。</summary>
    private bool TryGetRestored(string key, out IReadOnlyList<string> references)
    {
        lock (_restoreLock)
        {
            references = _restoredReferences;
            return string.Equals(key, _restoredKey, StringComparison.Ordinal);
        }
    }

    private IReadOnlyList<string> ApplyRestored(string key, IReadOnlyList<string> paths)
    {
        IReadOnlyList<string> applied;
        lock (_restoreLock)
        {
            // key 与 paths 必须成对更新：并发还原交错写会留下「keyB + pathsA」的错误组合。
            _restoredKey = key;
            _restoredReferences = paths;
            applied = _restoredReferences;
        }

        ReferencesRestored?.Invoke(this, EventArgs.Empty);
        return applied;
    }

    /// <summary>解析当前文本。编辑器正文不带头部（头部存在 _fileHeader 里），所以这里把文件头拼回去；
    /// 用户后来自己往正文里写了头部或指令注释时，以编辑器文本为准。</summary>
    private QueryDocument ParseForEdit()
    {
        try
        {
            var parsed = QueryDocument.Parse(Code);
            return parsed.HadHeader || parsed.IsFileBasedApp || _fileHeader is null
                ? parsed
                : new QueryDocument(_fileHeader, Code, hadHeader: false);
        }
        catch (QueryParseException)
        {
            return new QueryDocument(_fileHeader ?? new QueryHeader(), Code, hadHeader: false);
        }
    }

    /// <summary>落盘用的完整文档：编辑器正文 + 文件头（若正文没有自带头部）。</summary>
    public QueryDocument ParseForSave() => ParseForEdit();

    /// <summary>把修改后的头部写回编辑器文本（代码正文原样保留）。</summary>
    private void WriteHeader(QueryDocument document)
    {
        Code = document.WithHeader(document.Header).ToFileText();
        RaisePropertyChanged(nameof(NuGetReferences));
    }

    /// <summary>工具栏语言下拉。只有用户真的改过它才覆盖文件头里的类型。</summary>
    public string Language
    {
        get => _language;
        set
        {
            if (!SetProperty(ref _language, value))
            {
                return;
            }

            _languageOverride = KindFor(value);
            RaisePropertyChanged(nameof(IsFrameworkSelectorVisible));

            // 表达式页的内容取决于「是不是表达式模式」：语言改了而代码没改时，
            // 缓存键不变，得主动重算一次，否则页面上还挂着上一种模式的旧树。
            if (Output.IsExpressionTab)
            {
                _ = Output.SelectTabAsync(OutputTab.Expression);
            }
        }
    }

    /// <summary>工具栏运行时下拉。Auto 时让文件头（<c>#runtime</c>）说话。</summary>
    public RuntimeOption Runtime
    {
        get => _runtime;
        set
        {
            if (!SetProperty(ref _runtime, value ?? RuntimeCatalog.Options[0]))
            {
                return;
            }

            RaisePropertyChanged(nameof(IsFrameworkSelectorVisible));
        }
    }

    /// <summary>框架/运行时下拉只在 C# 文档上有意义；SQL 文档藏起来，跟 WPF 版一致。</summary>
    public bool IsFrameworkSelectorVisible => _languageOverride != QueryKind.Sql;

    /// <summary>编辑器状态栏：行列。由界面在光标移动时写进来（纯展示状态）。</summary>
    public string CaretText
    {
        get => _caretText;
        set => SetProperty(ref _caretText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (!SetProperty(ref _isRunning, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(RunLabel));
            RunCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
            // 输出区的空态与「运行中」徽标都看这个开关。
            Output.OnRunningChanged();
        }
    }

    public string RunLabel => IsRunning ? Loc("Run.Running", "运行中…") : Loc("Run.Run", "运行");

    public ObservableCollection<DocumentResult> Results { get; } = new();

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
    public async Task RunAsync()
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
        Output.BeginResultsBatch();

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var document = ParseForEdit();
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
                    .ExecuteSqlAsync("arc-sql", document.Code, sqlConnection, new ArcResultSink(this), cancellation.Token)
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
                AdditionalReferences = await RestoreNuGetAsync(cancellation.Token).ConfigureAwait(true),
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
            StatusText = "运行中…";
            // C# 也允许挂连接：脚本里直接 ADO.NET 时，会话会用同一份连接串打开它。
            var queryConnection = _connections is not null && Connection is not null
                ? await _connections.ResolveAsync(Connection, cancellation.Token).ConfigureAwait(true)
                : null;
            // 会话要复用：每次运行新建一个会重新做宿主握手，连续调试时手感很差。
            _session ??= _sessionFactory.Create(_executionOptions);
            await _session.StartAsync(cancellation.Token).ConfigureAwait(true);

            var summary = await _session
                .ExecuteAsync("arc-query", compiled.Query, new ArcResultSink(this), cancellation.Token, queryConnection)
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
            Output.EndResultsBatch();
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

    /// <summary>
    /// 编译带 PDB 的产物并把会话交给 netcoredbg：先停在用户代码第一行，再由调试指令推进。
    /// </summary>
    public async Task StartDebugAsync()
    {
        if (IsRunning || Debug.IsActive)
        {
            return;
        }

        if (!Debug.IsAvailable)
        {
            Add(new ErrorResult(
                Loc("Debug.NotAvailable", "调试不可用"),
                Loc("Debug.NoSessionFactory", "组合根没有注入调试会话工厂，请检查 Lp.Debugger 的装配。")));
            HasError = true;
            StatusText = Loc("Debug.NotAvailable", "调试不可用");
            return;
        }

        if (IsSqlQuery)
        {
            Add(new ErrorResult(
                Loc("Debug.NotSupportedSql", "不支持调试"),
                Loc("Debug.NotSupportedSqlDetail", "SQL 查询没有可调试的托管代码；请切换为 C# 查询。")));
            HasError = true;
            StatusText = Loc("Debug.NotSupportedSql", "不支持调试");
            return;
        }

        StatusText = Loc("Debug.Starting", "调试启动中…");
        HasError = false;
        _ranCode = Code;
        ClearResults();
        RaiseStalenessChanged();
        // 调试面板与编辑器是一体的：启动时把输出区让给「调试」页，并保证输出区展开。
        Settings.IsResultsVisible = true;
        Output.SelectDebugTab();

        try
        {
            var document = ParseForEdit();
            if (_languageOverride is { } overridden)
            {
                document.Header.SetKind(overridden);
            }

            // 调试编译需要真实源码路径：PDB 行号与编辑器一一对应，netcoredbg 才能高亮执行行。
            var debugDirectory = Path.Combine(Path.GetTempPath(), "Lp.Arc.Debug");
            Directory.CreateDirectory(debugDirectory);
            var sourcePath = Path.Combine(debugDirectory, _debugId + ".linq");
            await File.WriteAllTextAsync(sourcePath, Code).ConfigureAwait(true);

            var compileOptions = new CompileOptions
            {
                QueryDirectory = _executionOptions.WorkingDirectory ?? Environment.CurrentDirectory,
                EmitPdb = true,
                Optimize = false,
                SourcePath = sourcePath,
                RuntimeVersion = Runtime.Version ?? document.Header.RuntimeVersion,
                AdditionalReferences = await RestoreNuGetAsync(CancellationToken.None).ConfigureAwait(true),
            };

            var compiled = await _compiler
                .CompileAsync(document, compileOptions, CancellationToken.None)
                .ConfigureAwait(true);

            if (!compiled.IsSuccess || compiled.Query is null)
            {
                AddDiagnostics(compiled.Diagnostics);
                HasError = true;
                StatusText = Loc("Run.CompileFailed", "编译失败");
                return;
            }

            _compiledAssemblyPath = compiled.Query.AssemblyPath;
            var requestPath = Path.Combine(debugDirectory, _debugId + ".debug.json");
            await WriteDebugRequestAsync(compiled.Query, requestPath).ConfigureAwait(true);

            var options = new DebugLaunchOptions
            {
                // netcoredbg 以托管入口启动调试目标；宿主再按请求执行编译产物。
                ProgramPath = Path.Combine(AppContext.BaseDirectory, "Lp.Host.dll"),
                ProgramArguments = ["--debug-run", requestPath],
                WorkingDirectory = AppContext.BaseDirectory,
                SourcePath = sourcePath.Replace('\\', '/'),
                RunToLine = compiled.Query.FirstExecutableLine > 0 ? compiled.Query.FirstExecutableLine : null,
                TimeoutMs = 20000,
            };

            var specs = Breakpoints.Select(line => new BreakpointSpec(line)).ToArray();
            await Debug.StartAsync(this, options, specs, CancellationToken.None).ConfigureAwait(true);
            StatusText = Loc("Debug.Running", "调试中…");
        }
        catch (OperationCanceledException)
        {
            IsDebugging = false;
            StatusText = Loc("Run.Cancelled", "已取消");
        }
        catch (DebugSessionException ex)
        {
            IsDebugging = false;
            // 此时输出面板已切到「调试」页（见上方 SelectDebugTab）：失败原因必须写进调试页，
            // 否则只留在结果页会被切走的页签藏住，用户看到的是空白调试面板。
            Debug.ReportFailure(Loc("Debug.StartFailed", "调试启动失败") + ": " + ex.Message);
            Add(new ErrorResult(Loc("Debug.StartFailed", "调试启动失败"), ex.Message));
            HasError = true;
            StatusText = Loc("Debug.StartFailed", "调试启动失败");
        }
#pragma warning disable CA1031 // 调试启动失败必须给出可见回执：输出区不能因此把窗口带崩。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            IsDebugging = false;
            Debug.ReportFailure(Loc("Debug.StartFailed", "调试启动失败") + ": " + ex.Message);
            Add(new ErrorResult(Loc("Debug.StartFailed", "调试启动失败"), ex.Message));
            HasError = true;
            StatusText = Loc("Debug.StartFailed", "调试启动失败");
        }
    }

    /// <summary>结束当前调试会话（没有会话时是空操作）。</summary>
    public Task StopDebugAsync() => Debug.StopAsync();

    private static Task WriteDebugRequestAsync(CompiledQuery query, string requestPath)
    {
        var request = new
        {
            queryId = Path.GetFileNameWithoutExtension(requestPath),
            assemblyPath = query.AssemblyPath,
            pdbPath = query.PdbPath,
            entryTypeName = query.EntryTypeName,
            entryMethodName = query.EntryMethodName,
            isProgram = query.IsProgram,
            autoDumpResult = query.AutoDumpResult,
        };

        return File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, DebugRequestJson));
    }

    /// <summary>先软取消（会话内部），再撤掉等待中的编译/执行。</summary>
    public async Task CancelAsync()
    {
        StatusText = Loc("Run.Cancelling", "正在取消…");
        _cancellation?.Cancel();
        if (_session is not null)
        {
            await _session.CancelAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>先撤掉当前执行，等它真正退出后再跑一次。</summary>
    public async Task CancelAndRunAsync()
    {
        if (IsRunning)
        {
            await CancelAsync().ConfigureAwait(true);
            // CancelAsync 只是发出请求；RunAsync 的 finally 才是 IsRunning 落点。
            // 最多等 5 秒，宿主无响应时不要把界面卡死。
            for (var attempt = 0; attempt < 250 && IsRunning; attempt++)
            {
                await Task.Delay(20).ConfigureAwait(true);
            }
        }

        await RunAsync().ConfigureAwait(true);
    }

    /// <summary>清空当前结果区（不触发运行）。</summary>
    public void ClearResults()
    {
        RawHtml.Clear();
        Results.Clear();
        RaisePropertyChanged(nameof(HasResults));
        RaisePropertyChanged(nameof(ResultCountText));
        RaiseStalenessChanged();
        Output.OnResultsChanged();
    }

    /// <summary>给状态栏写一条一次性回执（GC、文件操作等）。</summary>
    public void ReportStatus(string status) => StatusText = status;

    /// <summary>会话侧回填本次下发的 SQL（只有走数据库驱动的查询才会调用）。</summary>
    public void SetExecutedSql(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql) || string.Equals(_executedSql, sql, StringComparison.Ordinal))
        {
            return;
        }

        _executedSql = sql;
        RaisePropertyChanged(nameof(ExecutedSql));
    }

    /// <summary>关窗时释放宿主；本地会话不释放会让编译出的程序集一直被加载。</summary>
    public async ValueTask DisposeSessionAsync()
    {
        _cancellation?.Cancel();
        Output.Ai?.Dispose();
        if (Debug.IsActive)
        {
            await Debug.StopAsync().ConfigureAwait(false);
        }

        // 先摘引用再释放：关窗时「Closing 发起的释放」和「Shutdown 发起的释放」可能撞在一起，
        // 两边都看到非空就会 Dispose 两次（进程隔离下第二次会对着已死的宿主发 RPC）。
        if (Interlocked.Exchange(ref _session, null) is { } session)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>关闭本标签：交给宿主处理（它要重排选中项并保证至少留一个文档）。</summary>
    public async Task CloseAsync()
    {
        if (_onClose is null)
        {
            // 没有宿主时（单测里直接 new 出来的文档）退化成只释放会话。
            await DisposeSessionAsync().ConfigureAwait(true);
            return;
        }

        await _onClose(this).ConfigureAwait(true);
    }

    /// <summary>
    /// 结果块到达（任意线程）。解析放后台线程，成品按到达顺序回界面线程应用。
    /// </summary>
    /// <remarks>
    /// HTML 块是 <c>XDocument</c> 全量解析、Grid 块是全表布局（列宽计算 + 行物化），
    /// 大块会把界面线程占住——违反语法树页已遵守的「后台算 + 回界面线程 Apply」约定。
    /// </remarks>
    internal void Accept(ResultChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (chunk.Kind == ResultPayloadKind.Sql)
        {
            // SQL 块不是「结果」：它只喂给 SQL 页签，不能混进结果列表。
            var sql = chunk.Text;
            _post(() => SetExecutedSql(sql));
            return;
        }

        _pendingChunks.Enqueue(chunk);
        if (Interlocked.Exchange(ref _chunkPumpRunning, 1) == 1)
        {
            return;
        }

        var pump = Task.Run(ProcessChunkQueueAsync);
        _chunkPumpTask = pump;
    }

    /// <summary>结果泵：后台逐块解析并按序回界面线程应用，直到队列清空且无人再入队。</summary>
    private async Task ProcessChunkQueueAsync()
    {
        while (true)
        {
            if (!_pendingChunks.TryDequeue(out var next))
            {
                // 释放单飞标志后必须复查队列：调用方「先入队、再查标志」，
                // 这里不复查就会丢掉「入队-泵刚退出」窗口里到达的块。
                Interlocked.Exchange(ref _chunkPumpRunning, 0);
                if (_pendingChunks.IsEmpty || Interlocked.Exchange(ref _chunkPumpRunning, 1) != 0)
                {
                    return;
                }

                continue;
            }

            try
            {
                IReadOnlyList<DocumentResult> items;
                try
                {
                    items = ToItems(next);
                }
                catch (Exception ex)
                {
                    // 解析失败降级成文本块：一个畸形 Dump 不能让结果泵停摆（否则后续块永远不上屏）。
                    items = [new TextResult(TitleOf(next), Loc("Results.ParseFailed", "结果解析失败") + "：" + ex.Message)];
                }

                await PostToUiAsync(() => ApplyChunk(next, items)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 界面侧应用失败（文档已关闭等）：丢弃本块，泵继续吃后面的。
            }
        }
    }

    /// <summary>
    /// 等待结果泵把已入队的块全部处理完。<see cref="RunAsync"/> 返回前必须排空——
    /// 它的契约是「结果全部写回后完成」，这也是离屏验收与单测的确定性时序点。
    /// </summary>
    internal async Task DrainPendingChunksAsync()
    {
        while (true)
        {
            var pump = _chunkPumpTask;
            if (pump is not null)
            {
                await pump.ConfigureAwait(true);
            }

            if (_pendingChunks.IsEmpty)
            {
                return;
            }

            // 泵退出与排空检查之间又有块入队：新泵的任务引用会出现在字段里，再等一轮。
        }
    }

    private void ApplyChunk(ResultChunk chunk, IReadOnlyList<DocumentResult> items)
    {
        if (chunk.Kind == ResultPayloadKind.Html && chunk.Html is { } html)
        {
            RawHtml.Add(html);
        }

        foreach (var item in items)
        {
            Add(item);
        }
    }

    /// <summary>把动作排进界面队列并等待其执行完。泵据此保证「解析 N+1」不会先于「应用 N」上屏。</summary>
    private Task PostToUiAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task;
    }

    /// <summary>会话状态变化（任意线程）。</summary>
    internal void AcceptStatus(QueryStatusInfo status)
    {
        ArgumentNullException.ThrowIfNull(status);
        _post(() =>
        {
            StatusText = status.Status switch
            {
                QueryStatus.Running => Loc("Run.Running", "运行中…"),
                QueryStatus.Completed => Loc("Run.Completed", "完成"),
                QueryStatus.Cancelled => Loc("Run.Cancelled", "已取消"),
                QueryStatus.Failed => Loc("Run.Failed", "运行失败"),
                _ => StatusText,
            };
        });
    }

    /// <summary>结果块队列：Accept 只入队，由单泵后台解析后按序回 UI 线程应用。</summary>
    private readonly ConcurrentQueue<ResultChunk> _pendingChunks = new();

    /// <summary>结果泵单飞标志（0/1）。保证解析并行度为一、且回 UI 顺序与块到达顺序一致。</summary>
    private int _chunkPumpRunning;

    /// <summary>最近一次启动的结果泵任务；排空等待据此收敛。</summary>
    private volatile Task? _chunkPumpTask;

    private static QueryKind? KindFor(string language) => language switch
    {
        "C# Program" => QueryKind.Program,
        "C# Expression" => QueryKind.Expression,
        "SQL" => QueryKind.Sql,
        _ => QueryKind.Statements,
    };

    private void ApplySummary(QueryExecutionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        switch (summary.Status)
        {
            case QueryStatus.Completed:
                StatusText = Loc("Run.Completed", "完成");
                break;
            case QueryStatus.Cancelled:
                StatusText = Loc("Run.Cancelled", "已取消");
                break;
            default:
                StatusText = Loc("Run.Failed", "运行失败");
                HasError = true;
                if (summary.Error is { } error)
                {
                    // ErrorDescriptor 只有本地化键与参数，不带成品文案；这里先给键与代码，等接入本地化再翻译。
                    Add(new ErrorResult(Loc("Results.Error", "错误"), $"{error.MessageKey}（{error.Code}）"));
                }

                break;
        }

        ElapsedText = $"{summary.Elapsed.TotalMilliseconds:F0} ms";
    }

    private void AddDiagnostics(IReadOnlyList<DiagnosticInfo> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity is DiagnosticSeverity.Hidden or DiagnosticSeverity.Info)
            {
                continue;
            }

            Add(new DiagnosticResult(
                diagnostic.Id,
                diagnostic.Message,
                diagnostic.StartLine,
                diagnostic.StartColumn,
                diagnostic.IsError));
        }
    }

    /// <summary>
    /// 一个块可能变成多块：HTML 里既有表格又有说明文字时，拆开才能各自用自己的排版。
    /// </summary>
    private IReadOnlyList<DocumentResult> ToItems(ResultChunk chunk) => chunk.Kind switch
    {
        ResultPayloadKind.Grid when chunk.Grid is { } grid =>
        [
            GridLayout.Build(TitleOf(chunk), grid.Columns, grid.Rows, grid.TotalRows),
        ],
        ResultPayloadKind.Html when !string.IsNullOrWhiteSpace(chunk.Html) =>
            HtmlDumpParser.Parse(chunk.Html, TitleOf(chunk)),
        ResultPayloadKind.Error => [new ErrorResult(Loc("Results.Error", "错误"), DescribeError(chunk))],
        _ => [new TextResult(TitleOf(chunk), chunk.Text ?? string.Empty)],
    };

    /// <summary>块标题：<c>Dump("名称")</c> 给的就是名称；没给时按种类给一个通用名。</summary>
    private static string TitleOf(ResultChunk chunk) => string.IsNullOrWhiteSpace(chunk.Title)
        ? chunk.Kind switch
        {
            ResultPayloadKind.Html or ResultPayloadKind.Grid => "Dump",
            ResultPayloadKind.Error => Loc("Results.Error", "错误"),
            _ => Loc("Results.Output", "输出"),
        }
        : chunk.Title;

    private static string DescribeError(ResultChunk chunk)
    {
        if (chunk.Error is not { } error)
        {
            return chunk.Text ?? Loc("Results.UnknownError", "未知错误");
        }

        var detail = string.IsNullOrWhiteSpace(error.Details) ? error.Message : $"{error.Message}\n\n{error.Details}";
        return string.IsNullOrWhiteSpace(error.ExceptionType) ? detail : $"{detail}\n\n（{error.ExceptionType}）";
    }

    private void Add(DocumentResult item)
    {
        Results.Add(item);
        RaisePropertyChanged(nameof(HasResults));
        RaisePropertyChanged(nameof(ResultCountText));
        RaiseStalenessChanged();
        Output.OnResultsChanged();
    }

    /// <summary>结果集一变动，「过期」的判定就可能翻转，标签要跟着重画。</summary>
    private void RaiseStalenessChanged()
    {
        RaisePropertyChanged(nameof(IsStale));
        RaisePropertyChanged(nameof(DisplayTitle));
    }
}
