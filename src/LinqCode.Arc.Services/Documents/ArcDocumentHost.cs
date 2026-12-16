using System.Collections.ObjectModel;
using System.Globalization;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

/// <summary>
/// 文档宿主：管一组文档标签，并把选中项的状态暴露给标题栏、状态栏与工具栏。
/// </summary>
/// <remarks>
/// 分工刻意写死在这里：
/// <list type="bullet">
/// <item>文档（<see cref="ArcDocument"/>）只知道自己那段代码与结果；</item>
/// <item>宿主知道有几个文档、谁在前台、关掉最后一个以后该补什么；</item>
/// <item>界面只管画，不认识「标签」这个概念。</item>
/// </list>
/// 三个依赖（编译器 / 会话工厂 / 执行选项）由宿主持有并下发给文档，
/// 这样测试注入一次桩就能覆盖多文档行为，不用给每个文档单独装配。
/// </remarks>
public sealed partial class ArcDocumentHost : ObservableObject
{
    private readonly IQueryCompiler _compiler;
    private readonly IQuerySessionFactory _sessionFactory;
    private readonly ExecutionOptions _executionOptions;
    private readonly Action<Action>? _post;
    private readonly IQueryInspectionService? _inspection;
    private readonly IQueryFileService? _files;
    private readonly IDebugSessionFactory? _debugFactory;
    private readonly ArcConnectionService? _connections;
    private readonly ArcAiAssistantService? _ai;
    private readonly IPackageRestorer? _restorer;
    private readonly ISemanticService? _semantic;
    private readonly IAiInlineCompletion? _inlineCompletion;

    private int _nextIndex;
    private ArcDocument? _selected;

    public ArcDocumentHost(
        IQueryCompiler compiler,
        IQuerySessionFactory sessionFactory,
        ExecutionOptions executionOptions,
        Action<Action>? post = null,
        IQueryInspectionService? inspection = null,
        IQueryFileService? files = null,
        IDebugSessionFactory? debugFactory = null,
        ArcConnectionService? connections = null,
        ArcAiAssistantService? ai = null,
        IPackageRestorer? restorer = null,
        ISemanticService? semantic = null,
        IAiInlineCompletion? inlineCompletion = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        ArgumentNullException.ThrowIfNull(executionOptions);

        _compiler = compiler;
        _sessionFactory = sessionFactory;
        _executionOptions = executionOptions;
        _post = post;
        _inspection = inspection;
        _files = files;
        _debugFactory = debugFactory;
        _connections = connections;
        _ai = ai;
        _restorer = restorer;
        _semantic = semantic;
        _inlineCompletion = inlineCompletion;

        NewDocumentCommand = new RelayCommand(() => NewDocument());
        NewDocumentSamePropertiesCommand = new RelayCommand(
            () => NewDocumentSameProperties(),
            () => SelectedDocument is not null);
        CloseDocumentCommand = new RelayCommand(
            () => SelectedDocument is { } document ? CloseAsync(document) : Task.CompletedTask);

        // 开局就有一个带示例的文档：新前端第一次打开得能看到「能跑出结果」。
        NewDocument(ArcDocument.SampleCode);
    }

    /// <summary>取本地化文案；没有装配本地化时退回调用处给的中文兜底。</summary>
    private static string Loc(string key, string fallback) =>
        ArcLocalizationHub.Current?[key] ?? fallback;

    /// <summary>所有标签，顺序即显示顺序。</summary>
    public ObservableCollection<ArcDocument> Documents { get; } = new();

    /// <summary>连接管理：标签的工具栏下拉与资源管理器 Schema 树共用同一份。</summary>
    public ArcConnectionService? Connections => _connections;

    /// <summary>壳层开关：与文档共用同一份，状态栏与各面板都绑它。</summary>
    public ArcShellSettings Settings { get; } = new();

    /// <summary>当前标签。设值时会同步各文档的 <see cref="ArcDocument.IsSelected"/>。</summary>
    public ArcDocument? SelectedDocument
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value))
            {
                return;
            }

            foreach (var document in Documents)
            {
                document.IsSelected = ReferenceEquals(document, value);
            }

            RaisePropertyChanged(nameof(HasSelection));
            RaisePropertyChanged(nameof(DocumentCountText));
            NewDocumentSamePropertiesCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasSelection => SelectedDocument is not null;

    /// <summary>状态栏用：文档数。</summary>
    public string DocumentCountText => ArcLocalizationHub.Current?.Format(
        "Documents.Count",
        Documents.Count.ToString(CultureInfo.InvariantCulture))
        ?? $"{Documents.Count} 个文档";

    public RelayCommand NewDocumentCommand { get; }

    /// <summary>按当前标签的语言与运行时新建一个空白脚本（Ctrl+Shift+N）。</summary>
    public RelayCommand NewDocumentSamePropertiesCommand { get; }

    /// <summary>关闭当前标签。关到最后一个时不会变成空窗口，而是补一个空白文档。</summary>
    public RelayCommand CloseDocumentCommand { get; }

    /// <summary>最近打开/保存过的文件；没有文件服务（离屏验收）时为空。</summary>
    public IReadOnlyList<string> RecentFiles => _files?.LoadRecentFiles() ?? [];

    /// <summary>直接切到某个文档（标签点击走这里；点已选中的标签是空操作）。</summary>
    public void Select(ArcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Documents.Contains(document))
        {
            SelectedDocument = document;
        }
    }

    /// <summary>插件命令要改的「当前脚本」：没有选中标签时返回 null。</summary>
    public ArcDocument? ActiveDocument => SelectedDocument;

    /// <summary>
    /// 关闭脏文档前的确认回调（界面注入）。返回 false 表示取消关闭；
    /// 选择「保存」时由界面自己调用 <see cref="SaveFile"/> / <see cref="SaveFileAs"/>。
    /// </summary>
    public Func<ArcDocument, Task<bool>>? ConfirmClose { get; set; }

    private void RaiseDocumentCountChanged()
    {
        RaisePropertyChanged(nameof(DocumentCountText));
        RaisePropertyChanged(nameof(HasSelection));
    }
}
