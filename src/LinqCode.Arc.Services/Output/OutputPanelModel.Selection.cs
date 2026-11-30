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
    // 切页签：同步版本与异步版本（异步会先保证内容就绪）。SetTab 是唯一真正改状态的地方。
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
}
