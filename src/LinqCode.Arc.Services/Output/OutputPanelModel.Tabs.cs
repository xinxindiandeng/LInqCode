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

public sealed partial class OutputPanelModel : ObservableObject
{
    // 页签状态：哪一页可见、页签标题、结果与调试面板的转发。XAML 里所有 IsXxxTab 绑定都在这。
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
}
