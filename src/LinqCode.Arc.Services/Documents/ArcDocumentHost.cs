using System.Collections.ObjectModel;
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
public sealed class ArcDocumentHost : ObservableObject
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
    public string DocumentCountText => $"{Documents.Count} 个文档";

    public RelayCommand NewDocumentCommand { get; }

    /// <summary>按当前标签的语言与运行时新建一个空白脚本（Ctrl+Shift+N）。</summary>
    public RelayCommand NewDocumentSamePropertiesCommand { get; }

    /// <summary>关闭当前标签。关到最后一个时不会变成空窗口，而是补一个空白文档。</summary>
    public RelayCommand CloseDocumentCommand { get; }

    /// <summary>最近打开/保存过的文件；没有文件服务（离屏验收）时为空。</summary>
    public IReadOnlyList<string> RecentFiles => _files?.LoadRecentFiles() ?? [];

    /// <param name="code">初始文本；留空表示新空白标签。</param>
    /// <returns>新建的文档。</returns>
    /// <remarks>
    /// 空白标签要落到「设置里的默认语言」上：语言下拉的初值就是它，
    /// 否则用户改了默认语言、新建标签却还是 C#，会以为设置没生效。
    /// </remarks>
    public ArcDocument NewDocument(string? code = null)
    {
        var title = $"Query{++_nextIndex}.linq";
        var document = CreateDocument(title, code ?? ArcDocument.BlankCode, filePath: null);
        if (code is null)
        {
            document.Language = Settings.DefaultLanguage;
        }

        return document;
    }

    /// <summary>沿用当前标签的语言与运行时，新建一个空白脚本。</summary>
    public ArcDocument NewDocumentSameProperties()
    {
        var source = SelectedDocument;
        var document = NewDocument();
        if (source is not null)
        {
            document.Language = source.Language;
            document.Runtime = source.Runtime;
            document.Connection = source.Connection;
        }

        return document;
    }

    /// <summary>
    /// 打开一个磁盘文件：已经开着就切过去，不重复开标签。
    /// </summary>
    /// <exception cref="InvalidOperationException">组合根没有注入文件服务。</exception>
    public ArcDocument OpenFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_files is null)
        {
            throw new InvalidOperationException(Loc("Documents.NoFileService", "当前组合根没有配置文件服务。"));
        }

        var fullPath = Path.GetFullPath(path);
        if (Documents.FirstOrDefault(document => string.Equals(
                document.FilePath,
                fullPath,
                StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            Select(existing);
            return existing;
        }

        var content = _files.Open(fullPath);

        // 文件头与正文分开传：LoadFile 要拿它决定「种类/引用是文件里写死的，还是按代码推断的」。
        var document = CreateDocument(
            Path.GetFileName(fullPath),
            content.Document.Code,
            fullPath,
            content.Document);
        _files.AddRecentFile(fullPath);
        return document;
    }

    /// <summary>写回原路径；从未保存过的新文档会抛异常，调用方应先走另存为。</summary>
    public void SaveFile(ArcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.FilePath is not { } path)
        {
            throw new InvalidOperationException(Loc("Documents.NoSavePath", "文档还没有保存路径，请使用另存为。"));
        }

        SaveFileAs(document, path);
    }

    /// <summary>保存到指定路径；没有扩展名时按 WPF 版补 <c>.linq</c>。</summary>
    public void SaveFileAs(ArcDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_files is null)
        {
            throw new InvalidOperationException(Loc("Documents.NoFileService", "当前组合根没有配置文件服务。"));
        }

        if (!Path.HasExtension(path))
        {
            path += ".linq";
        }

        var fullPath = Path.GetFullPath(path);

        // 走文档自己的 ParseForSave：文件头（种类/引用/NuGet）要跟着一起写回去，
        // 只 `QueryDocument.Parse(Code)` 会把头部整段丢掉，另存为之后引用全没了。
        _files.Save(fullPath, document.ParseForSave());
        document.MarkSaved(fullPath);
        _files.AddRecentFile(fullPath);
    }

    /// <summary>丢弃未保存改动，重新从磁盘读当前标签。</summary>
    public void RevertFile(ArcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_files is null || document.FilePath is not { } path || !File.Exists(path))
        {
            return;
        }

        var content = _files.Open(path);
        document.LoadFile(
            path,
            content.Document.Code,
            content.Document.HadHeader ? content.Document.Header : null);
    }

    /// <summary>把磁盘文件改名，并让标签指向新路径；未保存的改动仍然保留。</summary>
    public void RenameFile(ArcDocument document, string newName)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        if (document.FilePath is not { } path)
        {
            throw new InvalidOperationException(Loc("Documents.NoSavePathRename", "文档还没有保存路径，无法重命名。"));
        }

        if (!Path.HasExtension(newName))
        {
            newName += ".linq";
        }

        // 只接受文件名：用户想换目录应当走「另存为」。
        var fileName = Path.GetFileName(newName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException(Loc("Documents.EmptyFileName", "文件名不能为空。"), nameof(newName));
        }

        var target = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, fileName);
        if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (File.Exists(target))
        {
            throw new IOException(
                ArcLocalizationHub.Current?.Format("Documents.TargetExists", fileName)
                ?? $"目标文件已存在：{fileName}");
        }

        File.Move(path, target);
        document.MarkRenamed(target);
        _files?.AddRecentFile(target);
    }

    /// <summary>关闭全部标签；关完后由 <see cref="CloseAsync"/> 的既有规则补一个空白文档。</summary>
    public async Task CloseAllAsync()
    {
        foreach (var document in Documents.ToArray())
        {
            await CloseAsync(document).ConfigureAwait(true);
        }
    }

    /// <summary>只关没有改动的标签，至少保留一个。</summary>
    public async Task CloseUnmodifiedAsync()
    {
        foreach (var document in Documents.Where(candidate => !candidate.IsDirty).ToArray())
        {
            if (Documents.Count <= 1)
            {
                break;
            }

            await CloseAsync(document).ConfigureAwait(true);
        }
    }

    /// <param name="content">已解析的文件内容；只有「从磁盘打开」时才有，用来还原文件头。</param>
    private ArcDocument CreateDocument(string title, string code, string? filePath, QueryDocument? content = null)
    {
        var document = new ArcDocument(
            _compiler,
            _sessionFactory,
            _executionOptions,
            _post,
            title,
            code,
            onSelect: Select,
            onClose: CloseAsync,
            settings: Settings,
            inspection: _inspection,
            debugFactory: _debugFactory,
            connections: _connections,
            aiFactory: _ai is null ? null : _ai.CreatePanel,
            restorer: _restorer,
            semantic: _semantic,
            inlineCompletion: _inlineCompletion);

        if (filePath is not null)
        {
            document.LoadFile(
                filePath,
                code,
                content is not null && content.HadHeader ? content.Header : null);
        }

        Documents.Add(document);
        RaiseDocumentCountChanged();
        SelectedDocument = document;
        return document;
    }

    /// <summary>
    /// 关闭一个标签：先释放它的宿主会话，再决定新的选中项。
    /// </summary>
    /// <remarks>
    /// 选中项只在「关的正是当前标签」时才改：关后台标签不该把用户的视线拽走。
    /// 索引取 <c>min(原位置, 数量-1)</c>，于是关中间的标签会自然落到它右边那个。
    /// </remarks>
    public async Task CloseAsync(ArcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.IsDirty && ConfirmClose is { } confirm
            && !await confirm(document).ConfigureAwait(true))
        {
            return;
        }

        var index = Documents.IndexOf(document);
        if (index < 0)
        {
            return;
        }

        var wasSelected = ReferenceEquals(SelectedDocument, document);
        await document.DisposeSessionAsync().ConfigureAwait(true);
        Documents.RemoveAt(index);
        RaiseDocumentCountChanged();

        if (Documents.Count == 0)
        {
            // 关掉最后一个：补一个空白标签，而不是留一个没有编辑器的窗口。
            NewDocument();
            return;
        }

        if (wasSelected)
        {
            SelectedDocument = Documents[Math.Min(index, Documents.Count - 1)];
        }
    }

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

    /// <summary>关窗时统一释放：每个文档各有一个进程内会话。</summary>
    public async Task DisposeAllAsync()
    {
        foreach (var document in Documents.ToArray())
        {
            await document.DisposeSessionAsync().ConfigureAwait(false);
        }
    }

    private void RaiseDocumentCountChanged()
    {
        RaisePropertyChanged(nameof(DocumentCountText));
        RaisePropertyChanged(nameof(HasSelection));
    }
}
