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
public sealed partial class OutputPanelModel : ObservableObject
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

    /// <summary>表达式树已经算过的源码：代码与模式都没变就不重算（Roslyn 解析不便宜）。</summary>
    private string? _computedForCode;

    /// <summary>上次计算时是不是表达式模式：同一段代码切换语言后必须重算，否则会留下上一种模式的旧树。</summary>
    private bool _computedAsExpression;

    /// <summary>语法树已经算过的源码：反复切页签不重复解析；失败/取消不写，下次可重试。</summary>
    private string? _syntaxComputedForCode;

    /// <summary>语法树解析版本号：并发/过期结果比对它，旧快照不覆盖新代码的树。</summary>
    private int _syntaxLoadVersion;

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
}
