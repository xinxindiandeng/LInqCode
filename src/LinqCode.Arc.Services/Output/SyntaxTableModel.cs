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
public sealed class SyntaxTableModel : ObservableObject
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

    /// <summary>重新解析源码。代码没变时不重复解析（Roslyn 的解析 + 建行不便宜）。</summary>
    public void Load(string code, IQueryInspectionService? service)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            LoadFailed(Loc("Results.Syntax.Empty", "运行查询后可查看语法树。"));
            return;
        }

        if (service is null)
        {
            LoadFailed(Loc("Results.Syntax.Empty", "运行查询后可查看语法树。"));
            return;
        }

        try
        {
            Apply(service.BuildSyntaxTree(code));
        }
#pragma warning disable CA1031 // 破损代码可能让 Roslyn 抛任意异常；语法页只做提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LoadFailed(ArcLocalizationHub.Current?.Format("Results.Syntax.Failed", ex.Message)
            ?? $"语法树生成失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 把已经算好的快照装进表格。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="Load"/> 分开是因为解析要在后台线程跑、装表必须回到界面线程：
    /// 快照本身不可变，跨线程传是安全的；但 <see cref="Rows"/>/<see cref="GraphNodes"/> 的通知
    /// 会被控件直接消费（重建列、设 ItemsSource、重绘关系图），在工作线程上做会炸
    /// 「The calling thread cannot access this object」。
    /// </remarks>
    public void Apply(SyntaxTreeSnapshot snapshot)
    {
        _snapshot = snapshot;
        _collapsed.Clear();
        Truncated = snapshot.Truncated;
        Hint = snapshot.IsEmpty ? Loc("Results.Syntax.EmptyNodes", "这段代码没有可显示的语法节点。") : string.Empty;
        ClearSelection();
        RebuildRows();
    }

    /// <summary>生成失败/不可用：清空并把原因写进 <see cref="Hint"/>。</summary>
    public void LoadFailed(string hint)
    {
        _snapshot = null;
        _collapsed.Clear();
        Rows = [];
        GraphNodes = [];
        GraphTitle = string.Empty;
        ClearSelection();
        Truncated = false;
        Hint = hint;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    /// <summary>展开/收起一个节点（点展开器）。</summary>
    public void Toggle(int index)
    {
        if (_snapshot is null)
        {
            return;
        }

        if (!_collapsed.Remove(index))
        {
            _collapsed.Add(index);
        }

        RebuildRows();
    }

    public void ExpandAll()
    {
        _collapsed.Clear();
        RebuildRows();
    }

    public void CollapseAll()
    {
        if (_snapshot is null)
        {
            return;
        }

        _collapsed.Clear();
        foreach (var row in _snapshot.Rows)
        {
            if (row.HasChildren)
            {
                _collapsed.Add(row.Index);
            }
        }

        // 根节点折起来会只剩一行，太狠；保留根展开。
        if (_snapshot.Rows.Count > 0)
        {
            _collapsed.Remove(_snapshot.Rows[0].Index);
        }

        RebuildRows();
    }

    /// <summary>
    /// 选中一行：更新属性栏/路径栏/关系图高亮，并把区间抛给界面去选中编辑器文本。
    /// 行号不存在（被折叠或过滤掉）时清空选中。
    /// </summary>
    public void SelectRow(int index)
    {
        if (_snapshot is null)
        {
            ClearSelection();
            return;
        }

        SyntaxRow? row = null;
        foreach (var candidate in _snapshot.Rows)
        {
            if (candidate.Index == index)
            {
                row = candidate;
                break;
            }
        }

        if (row is null)
        {
            ClearSelection();
            return;
        }

        SelectedRowIndex = index;
        Detail.Select(_snapshot, index);
        SelectionChanged?.Invoke(this, index);

        // 零宽节点（缺失的标记）也照样抛：编辑器把光标放到那个位置，用户能看到「缺在这儿」。
        SpanSelected?.Invoke(this, new SyntaxSpan(row.Start, row.Length));
    }

    /// <summary>清空三方选中（属性栏回到提示语、关系图取消高亮）。</summary>
    public void ClearSelection()
    {
        var had = SelectedRowIndex >= 0;
        SelectedRowIndex = -1;
        Detail.Clear();
        if (had)
        {
            SelectionChanged?.Invoke(this, -1);
        }
    }

    private void RebuildRows()
    {
        if (_snapshot is null)
        {
            Rows = [];
            GraphNodes = [];
            GraphTitle = string.Empty;
            ClearSelection();
            return;
        }

        // 先攒到普通 List，最后一次性替换 —— 中途不能让界面看到半张表。
        var searching = !string.IsNullOrWhiteSpace(_search);
        var selection = searching ? BuildSearchSelection(_snapshot.Rows) : BuildCollapsedSelection(_snapshot.Rows);
        var rows = new List<SyntaxRowView>(selection.Count);
        foreach (var (row, expanded) in selection)
        {
            rows.Add(new SyntaxRowView(
                row.Index,
                row.DisplayKind,
                row.PropertyName,
                string.Create(CultureInfo.InvariantCulture, $"[{row.Start}..{row.End})"),
                Flatten(row.Text),
                row.Depth * IndentPerLevel,
                // 搜索时不给展开器：这时列表是「筛选结果」，不是树的子集，折叠状态没有意义。
                row.HasChildren && !searching,
                expanded,
                row.IsToken,
                row.IsTrivia,
                row.IsMissing));
        }

        Rows = rows;
        GraphNodes = BuildGraphNodes(selection);
        GraphTitle = _snapshot.Rows.Count > 0 ? _snapshot.Rows[0].DisplayKind : string.Empty;

        // 被折进去 / 被过滤掉的选中行要取消选中，否则属性栏会挂着一个表格里看不见的节点。
        if (SelectedRowIndex >= 0)
        {
            var stillVisible = false;
            foreach (var row in rows)
            {
                if (row.Index == SelectedRowIndex)
                {
                    stillVisible = true;
                    break;
                }
            }

            if (!stillVisible)
            {
                ClearSelection();
            }
        }
    }

    /// <summary>
    /// 把可见行转成关系图节点：父指针改成「最近可见祖先」，层级按可见链重算。
    /// </summary>
    /// <remarks>
    /// 不能直接用 <see cref="SyntaxRow.ParentIndex"/>：父行可能被折叠或被种类开关藏起来了，
    /// 那样连线会指向一个不存在的方框（布局层会把它当根，图就断成好几片）。
    /// </remarks>
    private IReadOnlyList<SyntaxGraphNode> BuildGraphNodes(List<(SyntaxRow Row, bool Expanded)> visible)
    {
        if (_snapshot is null || visible.Count == 0)
        {
            return [];
        }

        var parentByIndex = new Dictionary<int, int>(_snapshot.Rows.Count);
        foreach (var row in _snapshot.Rows)
        {
            parentByIndex[row.Index] = row.ParentIndex;
        }

        var slotByIndex = new Dictionary<int, int>(visible.Count);
        for (var slot = 0; slot < visible.Count; slot++)
        {
            slotByIndex[visible[slot].Row.Index] = slot;
        }

        var levels = new int[visible.Count];
        var nodes = new SyntaxGraphNode[visible.Count];
        for (var slot = 0; slot < visible.Count; slot++)
        {
            var row = visible[slot].Row;
            var parentSlot = -1;

            // 沿原始父链往上，第一个「也在可见集里」的祖先就是图上的父。
            var guard = 0;
            var ancestor = parentByIndex.TryGetValue(row.Index, out var declared) ? declared : -1;
            while (ancestor >= 0 && guard++ <= _snapshot.Rows.Count)
            {
                if (slotByIndex.TryGetValue(ancestor, out var candidate))
                {
                    parentSlot = candidate;
                    break;
                }

                ancestor = parentByIndex.TryGetValue(ancestor, out var next) ? next : -1;
            }

            var level = parentSlot >= 0 ? levels[parentSlot] + 1 : 0;
            levels[slot] = level;
            nodes[slot] = SyntaxGraphNode.From(
                row,
                parentSlot >= 0 ? visible[parentSlot].Row.Index : -1,
                level,
                visible[slot].Expanded);
        }

        return nodes;
    }

    /// <summary>
    /// 非搜索：按折叠状态过滤。<b>折叠不删行、只跳过子树</b>——
    /// 先序遍历里，深度大于被折叠节点的行都属于它，记住那个深度即可，不必建树。
    /// </summary>
    private List<(SyntaxRow Row, bool Expanded)> BuildCollapsedSelection(IReadOnlyList<SyntaxRow> source)
    {
        var result = new List<(SyntaxRow, bool)>(source.Count);
        var skipDeeperThan = int.MaxValue;

        foreach (var row in source)
        {
            if (row.Depth > skipDeeperThan)
            {
                continue;
            }

            skipDeeperThan = int.MaxValue;
            var collapsed = _collapsed.Contains(row.Index);
            if (collapsed)
            {
                skipDeeperThan = row.Depth;
            }

            if (!IsVisibleByKind(row))
            {
                continue;
            }

            result.Add((row, !collapsed));
        }

        return result;
    }

    /// <summary>
    /// 搜索：<b>忽略折叠</b>（否则搜到的行可能藏在折叠里，用户会以为没搜到），
    /// 并把命中行的<b>祖先链</b>一起带上——只列命中行的话缩进会跳级，看不出它在哪。
    /// </summary>
    private List<(SyntaxRow Row, bool Expanded)> BuildSearchSelection(IReadOnlyList<SyntaxRow> source)
    {
        var keep = new HashSet<int>();
        var ancestors = new List<SyntaxRow>();
        foreach (var row in source)
        {
            if (ancestors.Count > row.Depth)
            {
                ancestors.RemoveRange(row.Depth, ancestors.Count - row.Depth);
            }

            if (Matches(row))
            {
                keep.Add(row.Index);
                foreach (var ancestor in ancestors)
                {
                    keep.Add(ancestor.Index);
                }
            }

            ancestors.Add(row);
        }

        var result = new List<(SyntaxRow, bool)>(keep.Count);
        foreach (var row in source)
        {
            if (keep.Contains(row.Index) && IsVisibleByKind(row))
            {
                result.Add((row, false));
            }
        }

        return result;
    }

    /// <summary>三个复选框决定哪些「种类」上桌：琐碎优先判（它也可能同时是标记）。</summary>
    private bool IsVisibleByKind(SyntaxRow row) => row.IsTrivia
        ? ShowTrivia
        : row.IsToken
            ? ShowTokens
            : ShowNodes;

    private bool Matches(SyntaxRow row) =>
        row.DisplayKind.Contains(_search, StringComparison.OrdinalIgnoreCase)
        || row.PropertyName.Contains(_search, StringComparison.OrdinalIgnoreCase)
        || row.Text.Contains(_search, StringComparison.OrdinalIgnoreCase);

    /// <summary>把源码文本压成单行：表格里一个换行会撑成两行，整棵树就散了。</summary>
    private static string Flatten(string text)
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(character switch
            {
                '\r' => string.Empty,
                '\n' => "⏎",
                '\t' => " ",
                _ => character.ToString(),
            });
        }

        // 长文本截断显示，完整内容仍在编辑器里（点行即可选中）。
        return builder.Length <= 120 ? builder.ToString() : string.Concat(builder.ToString(0, 120), "…");
    }
}
