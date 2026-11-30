using System.Globalization;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

/// <summary>语法行对应的源码区间；界面据此在编辑器里选中。</summary>
/// <param name="Start">起始偏移（0 起，按 UTF-16 计）。</param>
/// <param name="Length">长度。</param>
public sealed record SyntaxSpan(int Start, int Length);

/// <summary>
/// 语法树表格的一行（已算好缩进与展开状态，界面只负责画）。
/// </summary>
/// <param name="Index">在完整快照里的行号，用于折叠/展开与选中。</param>
/// <param name="Kind">种类（节点类型名，或标记/琐碎的种类）。</param>
/// <param name="Property">在父节点上的属性名（<c>Members</c>、<c>SemicolonToken</c> 之类）。</param>
/// <param name="Span">位置文案：<c>[12..45)</c>。</param>
/// <param name="Text">该节点的源码文本（换行已折成 <c>⏎</c>，否则一行会撑成十行）。</param>
/// <param name="Indent">缩进像素：由层级算好，模板直接绑到 Margin。</param>
/// <param name="HasChildren">有子节点才显示展开器。</param>
/// <param name="IsExpanded">当前是否展开（决定展开器朝向）。</param>
/// <param name="IsToken">标记（关键字、标点）：浅色显示，和节点区分。</param>
/// <param name="IsTrivia">琐碎（空白、注释）：更浅，通常一眼略过。</param>
/// <param name="IsMissing">语法树里标「缺失」的节点，编译错误时会出现。</param>
public sealed record SyntaxRowView(
    int Index,
    string Kind,
    string Property,
    string Span,
    string Text,
    double Indent,
    bool HasChildren,
    bool IsExpanded,
    bool IsToken,
    bool IsTrivia,
    bool IsMissing);

/// <summary>
/// 语法页签的表格模型：完整快照 + 折叠状态 + 搜索过滤 → 可见行。
/// </summary>
/// <remarks>
/// 折叠不删行、只过滤：<see cref="SyntaxTreeSnapshot.Rows"/> 是先序排列的，
/// 所以「跳过被折叠节点的子树」可以用「记住要跳过的深度」一次遍历完成，不需要建树。
/// <para>
/// 搜索时忽略折叠（否则搜到的行可能藏在折叠里，用户会以为没搜到）。
/// </para>
/// </remarks>
public sealed partial class SyntaxTableModel : ObservableObject
{
    private const double IndentPerLevel = 14;

    private readonly HashSet<int> _collapsed = [];
    private SyntaxTreeSnapshot? _snapshot;
    private IReadOnlyList<SyntaxRowView> _rows = [];
    private IReadOnlyList<SyntaxGraphNode> _graphNodes = [];
    private string _graphTitle = string.Empty;
    private int _selectedIndex = -1;
    private string _search = string.Empty;
    private string _hint = string.Empty;
    private bool _truncated;
    private bool _showNodes = true;
    private bool _showTokens = true;
    private bool _showTrivia = true;

    public SyntaxTableModel()
    {
        ExpandAllCommand = new RelayCommand(ExpandAll);
        CollapseAllCommand = new RelayCommand(CollapseAll);
    }

    /// <summary>点击某行：把它的区间抛给界面去选中编辑器文本。</summary>
    public event EventHandler<SyntaxSpan>? SpanSelected;

    /// <summary>
    /// 选中行变化（可能是点表格、点关系图、点路径栏中的任一级）。
    /// 值为行号，<c>-1</c> 表示清空；表格据此把选中项挪过去。
    /// </summary>
    public event EventHandler<int>? SelectionChanged;

    /// <summary>
    /// 可见行。<b>整体替换，不做增量维护</b>：折叠/搜索/重载都是一次全新的列表。
    /// </summary>
    /// <remarks>
    /// 曾经用 <see cref="ObservableCollection{T}"/> 逐条 <c>Clear()</c> + <c>Add()</c>，
    /// 结果在离屏截图脚本里 <c>Dispatcher.RunJobs()</c> 泵消息时，
    /// <c>ItemsControl</c> 的容器生成器正在枚举旧集合 → <c>Collection was modified</c> 崩溃
    /// （391 行的语法树必现）。改成只换引用 + 一次 <c>PropertyChanged</c>，
    /// 界面整表重绑，既不重入也不丢状态。
    /// </remarks>
    public IReadOnlyList<SyntaxRowView> Rows
    {
        get => _rows;
        private set
        {
            _rows = value;
            RaisePropertyChanged(nameof(Rows));
            RaisePropertyChanged(nameof(IsEmpty));
            RaisePropertyChanged(nameof(HasRows));
            RaisePropertyChanged(nameof(TotalRows));
            RaisePropertyChanged(nameof(Summary));
        }
    }

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>
    /// 关系图要画的节点：<b>与可见行同源</b>（表格里被折叠/过滤掉的不出现），
    /// 但父指针换成了「最近的可见祖先」，所以关掉标记过滤后图仍是连通的一棵树。
    /// </summary>
    public IReadOnlyList<SyntaxGraphNode> GraphNodes
    {
        get => _graphNodes;
        private set
        {
            _graphNodes = value;
            RaisePropertyChanged(nameof(GraphNodes));
        }
    }

    /// <summary>关系图标题：根节点的种类（<c>CompilationUnitSyntax</c>）。</summary>
    public string GraphTitle
    {
        get => _graphTitle;
        private set => SetProperty(ref _graphTitle, value);
    }

    /// <summary>当前选中行号；<c>-1</c> 表示没选。表格、关系图、属性栏三方共用它。</summary>
    public int SelectedRowIndex
    {
        get => _selectedIndex;
        private set
        {
            if (SetProperty(ref _selectedIndex, value))
            {
                RaisePropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => SelectedRowIndex >= 0;

    /// <summary>右侧属性栏 + 底部路径栏的数据。</summary>
    public SyntaxDetailModel Detail { get; } = new();

    /// <summary>行数超上限被截断时为 true，界面上要明说（否则用户会以为语法树就这么点）。</summary>
    public bool Truncated
    {
        get => _truncated;
        private set => SetProperty(ref _truncated, value);
    }

    /// <summary>空表时的原因：没接检查服务 / 代码为空 / 生成失败。</summary>
    public string Hint
    {
        get => _hint;
        private set => SetProperty(ref _hint, value);
    }

    /// <summary>搜索框：按种类 / 属性名 / 文本过滤（大小写不敏感）。</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (!SetProperty(ref _search, value))
            {
                return;
            }

            RebuildRows();
        }
    }

    public RelayCommand ExpandAllCommand { get; }

    public RelayCommand CollapseAllCommand { get; }

    /// <summary>显示语法节点（<c>IdentifierNameSyntax</c> 这类）。</summary>
    public bool ShowNodes
    {
        get => _showNodes;
        set
        {
            if (SetProperty(ref _showNodes, value))
            {
                RebuildRows();
            }
        }
    }

    /// <summary>显示标记（关键字、标点、标识符）。</summary>
    public bool ShowTokens
    {
        get => _showTokens;
        set
        {
            if (SetProperty(ref _showTokens, value))
            {
                RebuildRows();
            }
        }
    }

    /// <summary>显示琐碎（空白、注释）。</summary>
    public bool ShowTrivia
    {
        get => _showTrivia;
        set
        {
            if (SetProperty(ref _showTrivia, value))
            {
                RebuildRows();
            }
        }
    }

    /// <summary>整棵树的原始行数（不受折叠/搜索影响），状态栏显示用。</summary>
    public int TotalRows => _snapshot?.Rows.Count ?? 0;

    /// <summary>有可见行。</summary>
    public bool HasRows => Rows.Count > 0;

    /// <summary>状态行：<c>显示 42 / 共 318 行</c>，折叠与搜索都影响前一个数字。</summary>
    public string Summary => TotalRows == 0
        ? string.Empty
        : ArcLocalizationHub.Current?.Format("Results.Syntax.RowSummary", Rows.Count, TotalRows)
            ?? string.Create(CultureInfo.InvariantCulture, $"显示 {Rows.Count} / 共 {TotalRows} 行");
}
