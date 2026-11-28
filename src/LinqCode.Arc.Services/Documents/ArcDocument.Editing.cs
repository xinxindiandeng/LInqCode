using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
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

    /// <summary>最近一次成功编译的产物路径；没有产物时为 null。</summary>
    public string? CompiledAssemblyPath => _compiledAssemblyPath;

    /// <summary>本次执行实际下发的 SQL；只有数据库驱动的查询会填。</summary>
    public string? ExecutedSql => _executedSql;

    /// <summary>内联补全端口；编辑器读它，未装配 AI 时为空。</summary>
    public IAiInlineCompletion? InlineCompletion => _inlineCompletion;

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
            // 分屏时副面板可能正停在表达式页，两块都要重算（缓存键在各自实例上）；
            // 停在别的页签的那块不能动，否则会替用户切走当前页。
            ForEachOutput(o =>
            {
                if (o.IsExpressionTab)
                {
                    _ = o.SelectTabAsync(OutputTab.Expression);
                }
            });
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

    /// <summary>界面侧的一次性提示（例如"请先选中要执行的代码"）：只改状态栏，不产生结果块。</summary>
    public void ShowStatusHint(string message) => StatusText = message;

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
            ForEachOutput(o => o.OnRunningChanged());
        }
    }

    public string RunLabel => IsRunning ? Loc("Run.Running", "运行中…") : Loc("Run.Run", "运行");

}
