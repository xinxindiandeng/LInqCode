using System.Collections.ObjectModel;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;

namespace LinqCode.Arc.Services.Documents;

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
public sealed partial class ArcDocument : ObservableObject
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

    /// <summary>构造输出面板要用的检查服务：分屏时第二块面板也照着同一份建。</summary>
    private readonly IQueryInspectionService? _inspection;

    /// <summary>AI 面板工厂：分屏时第二块面板同样要能挂 AI 页签。</summary>
    private readonly Func<ArcDocument, ArcAiPanelModel>? _aiFactory;

    /// <summary>光标处内联补全端口；未装配 AI 时为 null，编辑器据此不响应补全快捷键。</summary>
    private readonly IAiInlineCompletion? _inlineCompletion;

    /// <summary>第二块结果面板（分屏才有）。惰性创建：不分屏就完全不建，省掉一份检查/语法模型。</summary>
    private OutputPanelModel? _secondaryOutput;

    private ResultsPaneLayout _resultsLayout = ResultsPaneLayout.Single;
    private bool _isResultsFullScreen;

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

    /// <summary>结果块通道：Accept 只写入，单泵后台解析后按序回 UI 线程应用。</summary>
    /// <remarks>
    /// 这里原本是「ConcurrentQueue + Interlocked 单飞标志 + 释放后复查窗口 + 自旋」共约 60 行协议；
    /// 同一仓库的 <c>LocalQuerySession</c> 早已用 Channel 解决同一问题，故统一（架构审计 R-结果泵）。
    /// 锁只保护「换新一轮通道」这个短动作，消费本身不持锁。
    /// </remarks>
    private readonly object _chunkGate = new();

    private Channel<ResultChunk> _chunkChannel = CreateChunkChannel();

    /// <summary>当前一轮的消费任务；<see cref="DrainPendingChunksAsync"/> 据此收敛。</summary>
    private Task? _chunkPump;

    /// <summary>
    /// 本轮收到的结果块（按到达顺序）。折叠层级变化时要按原块重解析一遍 ——
    /// <see cref="Results"/> 里只剩「已经拆好的表格」，嵌套结构在解析时就被压平了，回不去。
    /// 存引用不存副本：块本身跑完就只读，重解析读的是同一份。
    /// </summary>
    private readonly List<ResultChunk> _resultChunks = [];

    // 原始 HTML 是「验收对照」用的第二份副本（导出走 Results，不读这里）。
    // 不设上限时，一个循环 Dump 大表的脚本会把同一份 HTML 在内存里留两遍。
    // ponytail: 按条数与总字符双上限裁掉最旧的块；天花板是「验收只看最近一批结果」。
    // 真需要完整原文时，改为从 _resultChunks 按需重投影，而不是放宽这两个常量。
    internal const int MaxRawHtmlChunks = 128;
    private const int MaxRawHtmlChars = 4_000_000;
    private int _rawHtmlChars;

    /// <summary>嵌套折叠层级（<see cref="ResultNesting.ShowAll"/> 表示全部展开）。</summary>
    private int _resultsNestingLevel = ResultNesting.ShowAll;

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
        ISemanticService? semantic = null,
        IAiInlineCompletion? inlineCompletion = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        ArgumentNullException.ThrowIfNull(executionOptions);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        _compiler = compiler;
        _sessionFactory = sessionFactory;
        _executionOptions = executionOptions;
        _onClose = onClose;
        _inspection = inspection;
        _aiFactory = aiFactory;
        _inlineCompletion = inlineCompletion;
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
        DisabledBreakpoints.CollectionChanged += OnBreakpointsCollectionChanged;
        Debug.PropertyChanged += OnDebugPropertyChanged;

        RunCommand = new RelayCommand(RunAsync, () => !IsRunning && !Debug.IsActive);
        CancelCommand = new RelayCommand(CancelAsync, () => IsRunning);
        SelectCommand = new RelayCommand(() => onSelect?.Invoke(this), () => onSelect is not null);
        CloseCommand = new RelayCommand(CloseAsync);

        // 分屏与全屏：三条命令都只是改状态，真正的行列重排由界面（DocumentPane）一处完成。
        SplitResultsVerticallyCommand = new RelayCommand(
            () => ResultsLayout = ResultsLayout.Toggle(ResultsPaneLayout.SplitVertical));
        SplitResultsHorizontallyCommand = new RelayCommand(
            () => ResultsLayout = ResultsLayout.Toggle(ResultsPaneLayout.SplitHorizontal));
        ToggleResultsFullScreenCommand = new RelayCommand(() => IsResultsFullScreen = !IsResultsFullScreen);
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    /// <summary>
    /// 本页签的查询标识。
    /// </summary>
    /// <remarks>
    /// 不能所有页签共用一个常量：控件事件与脚本命令都按查询标识查表（<c>ScriptSessions</c>），
    /// 多标签同时运行时共用常量会让 A 页签的点击落进 B 页签的调度器。
    /// </remarks>
    public string QueryId { get; } = "arc-" + Guid.NewGuid().ToString("N")[..8];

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

}
