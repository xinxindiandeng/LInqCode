using LinqCode.Abstractions.Inspection;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Shell;

public sealed partial class QueryTabViewModel : ObservableObject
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

    /// <summary>
    /// 结果区里的控件交互往哪儿送；由执行协调器在每次执行前挂上。
    /// </summary>
    /// <remarks>
    /// 做成回调而不是「持有会话」：页签视图只认识「有个地方能送事件」，
    /// 不认识 <c>IQuerySession</c> 与它的进程/管道细节 —— 那层替换或新增实现时这里不用改。
    /// </remarks>
    public Func<LinqCode.Abstractions.Results.ControlEvent, Task<bool>>? ControlInput { get; set; }

    /// <summary>
    /// 脚本发来的反向命令（聚焦 / 求值 / 清空）由谁执行；由结果区在绑定数据上下文时挂上。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="ControlInput"/> 正好相反方向：那个是「界面 → 脚本」，这个是「脚本 → 界面」。
    /// 两者都做成属性而不是构造函数参数，是因为它们由不同的人挂：
    /// 输入回调由执行协调器在每次执行前挂（它知道当前会话），
    /// 命令执行者由结果区自己挂（它才知道怎么在自己的 WebView 上执行）。
    /// </remarks>
    public LinqCode.Abstractions.Results.IControlCommandHost? CommandHost { get; set; }

    public static IReadOnlyList<string> LanguageOptions { get; } =
        ["C# Program", "C# Statement(s)", "C# Expression", "SQL"];

    public static IReadOnlyList<RuntimeOption> RuntimeOptions => RuntimeDetector.Options;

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
}
