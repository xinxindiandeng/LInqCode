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
    // 结果集：网格状态文案、结果集集合与选中项、是否只有网格、空/有图表/运行中四个判定。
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
}
