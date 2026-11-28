using System.Collections.ObjectModel;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Services.Output;

/// <summary>
/// 输出面板：页签、折叠、结果集、分页，以及表达式 / SQL / 检查 / 语法四个派生视图。
/// </summary>
/// <remarks>
/// 这一层是 WPF 版 <c>ResultsView</c> 去掉界面之后的形状：
/// <list type="bullet">
/// <item>它知道「一次运行产出了几张表、现在看第几张、这表有几页」；</item>
/// <item>它不知道表格控件长什么样、剪贴板怎么用、文件对话框怎么弹。</item>
/// </list>
/// 页签内容按需加载：切到「检查」才去反编译，切到「语法」才跑 Roslyn——
/// 一上来就把 IL、语法树、表达式树全算一遍会让 F5 之后的第一次显示明显变慢。
/// </remarks>
public sealed class OutputPanelModel : ObservableObject
{
    private readonly ArcDocument _document;
    private readonly IQueryInspectionService? _inspection;

    private OutputTab _selectedTab = OutputTab.Results;
    private bool _isCollapsed;
    private ArcResultSet? _selectedResultSet;
    private bool _isGridOnly;
    private string _expressionText = string.Empty;

    /// <summary>用户最后一次自己选的结果集（位置 + 标题），连续运行时据此还原选中项。</summary>
    private int _preferredIndex = -1;

    /// <summary>运行期合并计数与脏标记（界面线程访问）。</summary>
    private int _resultsBatchDepth;
    private bool _resultsPending;
    private string? _preferredTitle;

    /// <summary>正在按新的结果列表重设选中项：这时写进去的选中不算「用户选的」，别覆盖偏好。</summary>
    private bool _applyingResults;
    private string _expressionHint = string.Empty;
    private string _sqlText = string.Empty;
    private string _sqlHint = string.Empty;
    private string _gridStatusText = string.Empty;

    /// <summary>表达式树/语法树已经算过的源码：代码没变就不重算（Roslyn 解析不便宜）。</summary>
    private string? _computedForCode;

    /// <summary>上次计算时是不是表达式模式：同一段代码切换语言后必须重算，否则会留下上一种模式的旧树。</summary>
    private bool _computedAsExpression;

    public OutputPanelModel(ArcDocument document, IQueryInspectionService? inspection = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        _document = document;
        _inspection = inspection;

        Pager = new GridPager();
        Syntax = new SyntaxTableModel();
        Inspection = new InspectionModel(inspection);

        // 页签标题取 WPF 版同名的资源键（Results.Tab.*），两种宿主的输出面板文案保持一致；
        // 未装配本地化器（单元测试）时回退到中文资源里的同一句话。
        Tabs = new ObservableCollection<OutputTabItem>(
        [
            new(OutputTab.Results, Loc("Results.Tab.Results", "结果"), SelectTab),
            new(OutputTab.Expression, Loc("Results.Tab.Expression", "表达式"), SelectTab),
            new(OutputTab.Sql, Loc("Results.Tab.Sql", "SQL"), SelectTab),
            new(OutputTab.Inspection, Loc("Results.Tab.Inspection", "检查"), SelectTab),
            new(OutputTab.Syntax, Loc("Results.Tab.Syntax", "语法"), SelectTab),
            new(OutputTab.Debug, Loc("Results.Tab.Debug", "调试"), SelectTab),
            new(OutputTab.Ai, Loc("Results.Tab.Ai", "AI"), SelectTab),
        ]);
        Tabs[0].IsSelected = true;

        ToggleCollapsedCommand = new RelayCommand(() => IsCollapsed = !IsCollapsed);
    }

    /// <summary>页签条。界面直接按这个集合生成，不写死七个控件。</summary>
    public ObservableCollection<OutputTabItem> Tabs { get; }

    public GridPager Pager { get; }

    public SyntaxTableModel Syntax { get; }

    public InspectionModel Inspection { get; }

    /// <summary>「AI」页的会话模型；未装配 AI 服务时为空，页面显示未接入提示。</summary>
    public ArcAiPanelModel? Ai { get; private set; }

    public bool HasAi => Ai is not null;

    internal void AttachAi(ArcAiPanelModel panel)
    {
        Ai = panel;
        RaisePropertyChanged(nameof(Ai));
        RaisePropertyChanged(nameof(HasAi));
    }

    public RelayCommand ToggleCollapsedCommand { get; }

    /// <summary>
    /// 取词：键存在用本地化文本，否则回退（与 WPF 的 <c>?? 兜底文案</c> 同一套路）。
    /// </summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    /// <summary>折叠后只留页签条：和 WPF 的左三角一样，把编辑区还回去。</summary>
    public bool IsCollapsed
    {
        get => _isCollapsed;
        set => SetProperty(ref _isCollapsed, value);
    }

    public OutputTab SelectedTab => _selectedTab;

    public string SelectedTabTitle => Tabs.First(tab => tab.Tab == _selectedTab).Title;

    // —— 页签内容用「布尔可见性」暴露：Avalonia 没有内置的枚举→可见性转换器，
    //    与其写一个转换器再在 XAML 里到处用，不如让模型把七个布尔值都算好。
    public bool IsResultsTab => _selectedTab == OutputTab.Results;

    public bool IsExpressionTab => _selectedTab == OutputTab.Expression;

    public bool IsSqlTab => _selectedTab == OutputTab.Sql;

    public bool IsInspectionTab => _selectedTab == OutputTab.Inspection;

    public bool IsSyntaxTab => _selectedTab == OutputTab.Syntax;

    public bool IsDebugTab => _selectedTab == OutputTab.Debug;

    public bool IsAiTab => _selectedTab == OutputTab.Ai;

    /// <summary>结果块列表（混合输出时的块视图直接绑它，省掉界面再去文档里绕一圈）。</summary>
    public ObservableCollection<DocumentResult> Results => _document.Results;

    /// <summary>「调试」页的内容模型：状态、断点、调用栈、变量与适配器输出。</summary>
    public ArcDebugController Debug => _document.Debug;

    /// <summary>表格页的状态行：复制/导出的回执与失败原因。</summary>
    public string GridStatusText
    {
        get => _gridStatusText;
        set => SetProperty(ref _gridStatusText, value);
    }

    /// <summary>一次运行产出的表格集合（只有一个时选择器仍显示，与 WPF 版一致）。</summary>
    public BulkObservableCollection<ArcResultSet> ResultSets { get; } = new();

    /// <summary>表格页当前显示的结果集。换它就会把分页复位到第一页。</summary>
    public ArcResultSet? SelectedResultSet
    {
        get => _selectedResultSet;
        set
        {
            if (!SetProperty(ref _selectedResultSet, value))
            {
                return;
            }

            if (!_applyingResults)
            {
                // 用户自己换的表：记住位置与标题，下次运行结束还停在这张。
                _preferredIndex = value is null ? -1 : ResultSets.IndexOf(value);
                _preferredTitle = value?.Title;
            }

            Pager.Load(value?.Grid);
        }
    }

    /// <summary>
    /// 结果全是表格时才走「原生表格」路径。
    /// </summary>
    /// <remarks>
    /// 混着文本/错误的结果（一次 <c>Dump</c> 又有表又有标量）走块列表：
    /// 表格控件只能显示一张表，把标量塞进单元格反而看不清。
    /// </remarks>
    public bool IsGridOnly
    {
        get => _isGridOnly;
        private set => SetProperty(ref _isGridOnly, value);
    }

    /// <summary>没有结果且不在运行：显示「按 F5 运行」的空态。</summary>
    public bool IsEmpty => _document.Results.Count == 0 && !_document.IsRunning;

    /// <summary>结果里有图表：决定「导出图表 SVG」按钮是否出现。</summary>
    /// <remarks>
    /// 不在界面里用转换器判断「集合里有没有 ChartResult」：Avalonia 的绑定没有现成的
    /// 「集合类型筛选」转换器，写一个只会让 XAML 多一处需要维护的类型知识。
    /// </remarks>
    public bool HasCharts => _document.Results.OfType<ChartResult>().Any();

    public bool IsRunning => _document.IsRunning;

    public string ExpressionText
    {
        get => _expressionText;
        private set
        {
            if (SetProperty(ref _expressionText, value))
            {
                RaisePropertyChanged(nameof(HasExpressionText));
            }
        }
    }

    /// <summary>有内容才显示正文，否则显示原因——空白页什么都不说最让人困惑。</summary>
    public bool HasExpressionText => !string.IsNullOrEmpty(_expressionText);

    /// <summary>表达式页为空时的原因（不是表达式查询 / 没接检查服务），比空白页有用。</summary>
    public string ExpressionHint
    {
        get => _expressionHint;
        private set => SetProperty(ref _expressionHint, value);
    }

    public string SqlText
    {
        get => _sqlText;
        private set
        {
            if (SetProperty(ref _sqlText, value))
            {
                RaisePropertyChanged(nameof(HasSqlText));
            }
        }
    }

    public bool HasSqlText => !string.IsNullOrEmpty(_sqlText);

    public string SqlHint
    {
        get => _sqlHint;
        private set => SetProperty(ref _sqlHint, value);
    }

    /// <summary>把页签切到「调试」（启动调试时调用）；不触发任何内容加载。</summary>
    public void SelectDebugTab() => SetTab(OutputTab.Debug);

    public void SelectAiTab() => SetTab(OutputTab.Ai);

    /// <summary>
    /// 把当前页签切到 <paramref name="tab"/> 并保证内容已就绪。
    /// </summary>
    /// <remarks>
    /// 界面只调这一个方法（页签命令里调）；测试则 <c>await</c> 它——
    /// 这样「切页签 → 内容准备好」是一条可断言的时序，而不是 fire-and-forget。
    /// </remarks>
    public async Task SelectTabAsync(OutputTab tab, CancellationToken cancellationToken = default)
    {
        SetTab(tab);
        await EnsureContentAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>按当前页签加载所需内容；加载失败只写提示，不抛（输出区不该把整个窗口带崩）。</summary>
    public async Task EnsureContentAsync(CancellationToken cancellationToken = default)
    {
        switch (_selectedTab)
        {
            case OutputTab.Expression:
                await EnsureExpressionAsync(cancellationToken).ConfigureAwait(true);
                break;
            case OutputTab.Sql:
                RefreshSql();
                break;
            case OutputTab.Syntax:
                await EnsureSyntaxAsync(cancellationToken).ConfigureAwait(true);
                break;
            case OutputTab.Inspection:
                await Inspection.LoadAsync(_document.CompiledAssemblyPath, cancellationToken).ConfigureAwait(true);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// 结果集变了（新一次运行、或结果被清空）。由 <see cref="ArcDocument"/> 在结果变动时调用。
    /// </summary>
    /// <remarks>
    /// 运行期间由 <see cref="BeginResultsBatch"/>/<see cref="EndResultsBatch"/> 包裹：
    /// 每个结果块到达都全量重建结果集 + 整表拷贝（<see cref="GridPager.Load"/>）是 O(n²)，
    /// 运行中只记脏标记，运行结束一次性刷新。
    /// </remarks>
    public void OnResultsChanged()
    {
        if (_resultsBatchDepth > 0)
        {
            _resultsPending = true;
            return;
        }

        RebuildResults();
    }

    /// <summary>开始合并结果刷新。必须在界面线程调用（与 <see cref="OnResultsChanged"/> 同一线程模型）。</summary>
    public void BeginResultsBatch() => _resultsBatchDepth++;

    /// <summary>结束合并；期间有过变更就做一次全量重建。</summary>
    public void EndResultsBatch()
    {
        if (_resultsBatchDepth > 0 && --_resultsBatchDepth == 0 && _resultsPending)
        {
            _resultsPending = false;
            RebuildResults();
        }
    }

    private void RebuildResults()
    {
        var grids = _document.Results.OfType<GridResult>().ToArray();
        var sets = new List<ArcResultSet>(grids.Length);
        for (var index = 0; index < grids.Length; index++)
        {
            // 无名表格的回退标题与 WPF 版一致（Grid.ResultSet）；标题用于「连续运行还原选中项」的比对。
            var title = string.IsNullOrWhiteSpace(grids[index].Title)
                ? ArcLocalizationHub.Current?.Format("Grid.ResultSet", index + 1) ?? $"结果 {index + 1}"
                : grids[index].Title;
            sets.Add(new ArcResultSet(title, grids[index]));
        }

        // 攒好后一次换掉：逐条 Add 会在 Reset 之后继续发通知，选中项重建期间的重入就是「集合已修改」。
        ResultSets.ReplaceAll(sets);

        IsGridOnly = _document.Results.Count > 0 && grids.Length == _document.Results.Count;
        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(IsRunning));
        RaisePropertyChanged(nameof(HasCharts));

        // 连续 F5 时用户看的是哪张，刷新后还在哪张。
        // 先按用户选过的位置认（同名表格很常见，两个 Dump 都叫「Dump」），位置对不上再按标题找。
        // 位置/标题记在字段里而不是「重建前的 SelectedResultSet」上：结果是一块一块加进来的，
        // 重建过程中选中项会被临时折回第一张，用当前值当依据就会一路错下去。
        ArcResultSet? keep = null;
        if (_preferredIndex >= 0 && _preferredIndex < ResultSets.Count
            && string.Equals(ResultSets[_preferredIndex].Title, _preferredTitle, StringComparison.Ordinal))
        {
            keep = ResultSets[_preferredIndex];
        }
        else if (_preferredTitle is not null)
        {
            keep = ResultSets.FirstOrDefault(set => string.Equals(set.Title, _preferredTitle, StringComparison.Ordinal));
        }

        _applyingResults = true;
        try
        {
            SelectedResultSet = keep ?? (ResultSets.Count > 0 ? ResultSets[0] : null);
        }
        finally
        {
            _applyingResults = false;
        }

        if (ResultSets.Count == 0)
        {
            // 没有表格了：分页条要跟着清空，否则会留着上一轮的「第 1-500 行」。
            Pager.Load(null);
        }
    }

    /// <summary>运行状态变化时刷新空态与运行徽标（结果没变，但「正在跑」变了）。</summary>
    public void OnRunningChanged()
    {
        RaisePropertyChanged(nameof(IsRunning));
        RaisePropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// 只切页签、不加载内容。
    /// <para>
    /// 给分屏时刚建出来的副面板挑一个初始页签用：那一刻还没人看它，
    /// 为了「切页签」去跑一次语法树解析是白花的钱，而且异步失败也没人接。
    /// </para>
    /// </summary>
    public void SelectTabWithoutLoading(OutputTab tab) => SetTab(tab);

    private void SelectTab(OutputTab tab)
    {
        // 页签点击走这里：界面不 await，用 fire-and-forget 把内容补上。
        _ = SelectTabAsync(tab, CancellationToken.None);
    }

    private void SetTab(OutputTab tab)
    {
        if (_selectedTab == tab)
        {
            return;
        }

        _selectedTab = tab;
        foreach (var item in Tabs)
        {
            item.IsSelected = item.Tab == tab;
        }

        RaisePropertyChanged(nameof(SelectedTab));
        RaisePropertyChanged(nameof(SelectedTabTitle));
        RaisePropertyChanged(nameof(IsResultsTab));
        RaisePropertyChanged(nameof(IsExpressionTab));
        RaisePropertyChanged(nameof(IsSqlTab));
        RaisePropertyChanged(nameof(IsInspectionTab));
        RaisePropertyChanged(nameof(IsSyntaxTab));
        RaisePropertyChanged(nameof(IsDebugTab));
        RaisePropertyChanged(nameof(IsAiTab));
    }

    private async Task EnsureExpressionAsync(CancellationToken cancellationToken)
    {
        var code = _document.Code;
        var isExpression = _document.IsExpressionQuery;
        if (string.Equals(_computedForCode, code, StringComparison.Ordinal) && _computedAsExpression == isExpression)
        {
            return;
        }

        _computedForCode = code;
        _computedAsExpression = isExpression;

        if (_inspection is null)
        {
            ExpressionText = string.Empty;
            ExpressionHint = Loc("Results.Expression.NoService", "检查服务未接入：表达式树需要 Roslyn 语义服务。");
            return;
        }

        if (!isExpression)
        {
            // 语句模式没有「一个表达式」可言：硬算只会得到一棵包着整段代码的树。
            // 提示文案与 WPF 版同一资源键（Results.Expression.Empty）。
            ExpressionText = string.Empty;
            ExpressionHint = Loc("Results.Expression.Empty", "λ 视图仅适用于 C# Expression 查询。");
            return;
        }

        try
        {
            ExpressionText = await Task
                .Run(() => _inspection.DumpExpression(code), cancellationToken)
                .ConfigureAwait(true);
            ExpressionHint = string.IsNullOrWhiteSpace(ExpressionText)
                ? Loc("Results.Expression.Empty", "λ 视图仅适用于 C# Expression 查询。")
                : string.Empty;
        }
        catch (OperationCanceledException)
        {
            ExpressionHint = Loc("Results.Cancelled", "查询已取消。");
        }
#pragma warning disable CA1031 // 语义服务对破损代码可能抛任意异常；输出区不能因此崩掉。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ExpressionText = string.Empty;
            ExpressionHint = ArcLocalizationHub.Current?.Format("Results.Expression.Failed", ex.Message)
                ?? $"表达式树生成失败：{ex.Message}";
        }
    }

    private void RefreshSql()
    {
        if (_document.IsSqlQuery)
        {
            SqlText = _document.Code;
            SqlHint = string.Empty;
            return;
        }

        SqlText = _document.ExecutedSql ?? string.Empty;
        SqlHint = string.IsNullOrWhiteSpace(SqlText)
            ? Loc("Results.Sql.Empty", "本次查询未使用 SQL。")
            : string.Empty;
    }

    private async Task EnsureSyntaxAsync(CancellationToken cancellationToken)
    {
        var code = _document.Code;
        if (string.IsNullOrWhiteSpace(code))
        {
            Syntax.LoadFailed(Loc("Results.Syntax.Empty", "运行查询后可查看语法树。"));
            return;
        }

        if (_inspection is null)
        {
            Syntax.LoadFailed(Loc("Results.Syntax.Empty", "运行查询后可查看语法树。"));
            return;
        }

        try
        {
            // 解析（Roslyn 建树 + 建行）放后台；装表必须回界面线程，
            // 否则 Rows/GraphNodes 的通知会让控件在工作线程上重绑 ItemsSource、重绘关系图。
            var snapshot = await Task.Run(() => _inspection.BuildSyntaxTree(code), cancellationToken)
                .ConfigureAwait(true);
            Syntax.Apply(snapshot);
        }
        catch (OperationCanceledException)
        {
            Syntax.LoadFailed(Loc("Results.Cancelled", "查询已取消。"));
        }
#pragma warning disable CA1031 // 同上：语法树是只读辅助视图，失败只写提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Syntax.LoadFailed(ArcLocalizationHub.Current?.Format("Results.Syntax.Failed", ex.Message)
                ?? $"语法树生成失败：{ex.Message}");
        }
    }
}
