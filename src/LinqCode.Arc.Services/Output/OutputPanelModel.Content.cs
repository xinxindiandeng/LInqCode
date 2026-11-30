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
    // 内容刷新：批量窗口（Begin/End）与重建入口。批量窗口漏配对会让结果集刷新丢帧。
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
}
