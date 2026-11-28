using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    /// <summary>输出面板（页签、结果集、分页、检查/语法视图）。界面把结果区整块绑给它。</summary>
    public OutputPanelModel Output { get; }

    /// <summary>
    /// 第二块结果面板；只在分屏时存在，未分屏时为 <c>null</c>。
    /// <para>
    /// 【为什么要第二块而不是复制内容】分屏的用处是「同一份结果换个角度看」——左边 Dump、右边 SQL。
    /// 因此两块必须是各自独立的页签状态，只是共享同一批结果数据（数据仍在文档上）。
    /// </para>
    /// </summary>
    public OutputPanelModel? SecondaryOutput => _secondaryOutput;

    /// <summary>结果区分屏方式。改它会（必要时）建第二块面板并通知界面重排行列。</summary>
    public ResultsPaneLayout ResultsLayout
    {
        get => _resultsLayout;
        set
        {
            if (_resultsLayout == value)
            {
                return;
            }

            _resultsLayout = value;

            // 【顺序有讲究】副面板必须在发通知之前建好：界面收到 ResultsLayout 就会立刻
            // 重排行列，那一刻 SecondaryOutput 若还是 null，它只能按单面板排 ——
            // 表现就是「点了分屏，画面没动，再点一次别的东西才突然分成两块」。
            EnsureSecondaryOutput();

            // 分屏瞬间两块往往停在同一页签，看不出分屏的意义：把副面板先挪到下一个页签。
            if (value.IsSplit() && _secondaryOutput is { } secondary)
            {
                var tabs = secondary.Tabs;
                var current = tabs.ToList().FindIndex(tab => tab.Tab == secondary.SelectedTab);
                secondary.SelectTabWithoutLoading(tabs[(current + 1) % tabs.Count].Tab);
            }

            RaisePropertyChanged(nameof(ResultsLayout));
            RaisePropertyChanged(nameof(IsResultsSplit));
            RaisePropertyChanged(nameof(IsResultsSplitVertically));
            RaisePropertyChanged(nameof(IsResultsSplitHorizontally));
        }
    }

    /// <summary>是否处于任一分屏状态。</summary>
    public bool IsResultsSplit => _resultsLayout.IsSplit();

    /// <summary>左右分屏（分割线竖直）。菜单勾选态绑这个。</summary>
    public bool IsResultsSplitVertically => _resultsLayout.IsVertical();

    /// <summary>上下分屏（分割线水平）。菜单勾选态绑这个。</summary>
    public bool IsResultsSplitHorizontally => _resultsLayout == ResultsPaneLayout.SplitHorizontal;

    /// <summary>
    /// 结果区是否全屏：压掉工具栏、查找条与编辑器，让结果吃掉整个面板。
    /// <para>状态栏保留，否则用户没有可见的退出入口提示。</para>
    /// </summary>
    public bool IsResultsFullScreen
    {
        get => _isResultsFullScreen;
        set => SetProperty(ref _isResultsFullScreen, value);
    }

    public ICommand SplitResultsVerticallyCommand { get; }

    public ICommand SplitResultsHorizontallyCommand { get; }

    public ICommand ToggleResultsFullScreenCommand { get; }

    /// <summary>
    /// 对「当前存在的每一块结果面板」执行同一个动作。
    /// <para>
    /// 【统一出口的理由】文档里对输出面板的每次通知（开跑、结果合并、切调试页、AI 释放……）
    /// 都必须同时落到副面板，否则分屏后两块会一块新一块旧。这类调用点一多就容易漏一处，
    /// 所以只在这里判断「有没有第二块」，调用方一律写 <c>ForEachOutput(o =&gt; ...)</c>。
    /// </para>
    /// </summary>
    private void ForEachOutput(Action<OutputPanelModel> action)
    {
        action(Output);
        if (_secondaryOutput is { } secondary)
        {
            action(secondary);
        }
    }

    /// <summary>按需创建第二块面板；已经建过就复用（反复分屏不会堆对象）。</summary>
    private void EnsureSecondaryOutput()
    {
        if (_secondaryOutput is not null || !_resultsLayout.IsSplit())
        {
            return;
        }

        var secondary = new OutputPanelModel(this, _inspection);
        if (_aiFactory is not null)
        {
            secondary.AttachAi(_aiFactory(this));
        }

        // 新面板是空的：分屏那一刻已经有结果时，副面板不重建就永远是「暂无结果」。
        secondary.OnResultsChanged();

        _secondaryOutput = secondary;
        RaisePropertyChanged(nameof(SecondaryOutput));
    }

}
