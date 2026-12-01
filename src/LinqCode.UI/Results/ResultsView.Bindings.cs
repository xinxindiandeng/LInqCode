using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>Syntax 页签选中的源码区间，冒泡给宿主窗口，由编辑器画高亮。</summary>
    public event EventHandler<SyntaxSpanSelection>? SyntaxSpanSelected;

    /// <summary>
    /// 点中了图表里的数据点：宿主据此把分类/数值带到编辑器。
    /// </summary>
    /// <remarks>
    /// 结果页是 WebView 里的静态 HTML，点事件只能由注入的脚本回传坐标；
    /// 判定（点没点中数据点、该带什么）在内核，本类只负责「翻译一条消息 → 发一个事件」。
    /// 分屏时两个 <see cref="ResultsView"/> 各自发事件，宿主统一插到当前页签的编辑器。
    /// </remarks>
    public event EventHandler<ChartDrillDownRequest>? ChartDrillDownRequested;

    /// <summary>
    /// 自动滚动结果到末尾：每次结果刷新后贴底（参考实现的 <c>Auto Scroll Results to End</c>）。
    /// </summary>
    /// <remarks>
    /// 只对 WebView 生效：文档是每次重新导航的，靠 <c>NavigationCompleted</c> 之后补一条脚本，
    /// 而不是在宿主上维持一个滚动位置（新文档没有旧位置可继承）。
    /// </remarks>
    public bool AutoScrollToEnd { get; set; }

    /// <summary>AI 页签的快捷问题（空串表示只打开助手），由宿主窗口转给 MainViewModel。</summary>
    public event EventHandler<string>? AiPromptRequested;

    private void OnSyntaxSpanSelected(object? sender, SyntaxSpanSelection e) => SyntaxSpanSelected?.Invoke(this, e);

    /// <summary>打开 AI 页签并把问题交给内嵌对话；没有面板时退回完整助手。</summary>
    public void AskAi(string? prompt)
    {
        EnsureTabContent("ai");
        if (AiTab.IsChecked != true)
        {
            AiTab.IsChecked = true;
        }

        ShowTab("ai");
        _aiPanel?.Ask(prompt);
    }

    private void OnOpenAssistantRequested(object? sender, EventArgs e) =>
        AiPromptRequested?.Invoke(this, string.Empty);

    private static void OnAiServicesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (((ResultsView)d)._aiPanel is { } panel)
        {
            panel.Services = e.NewValue as AiPanelServices;
        }
    }

    public IEnumerable? Chunks
    {
        get => (IEnumerable?)GetValue(ChunksProperty);
        set => SetValue(ChunksProperty, value);
    }

    public bool IsRunning
    {
        get => (bool)GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    /// <summary>嵌套折叠层级：绑定到当前标签的 <see cref="QueryTabViewModel.ResultsNestingLevel"/>。</summary>
    public int NestingLevel
    {
        get => (int)GetValue(NestingLevelProperty);
        set => SetValue(NestingLevelProperty, value);
    }

    /// <summary>AI 端口由窗口注入；结果区不认识 MainViewModel，也不直接引用 AI 实现。</summary>
    public AiPanelServices? AiServices
    {
        get => (AiPanelServices?)GetValue(AiServicesProperty);
        set => SetValue(AiServicesProperty, value);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as QueryTabViewModel;
        if (_viewModel is not null)
        {
            // 反向通道：脚本发来的 Focus / Eval 落到本视图的 WebView 上（不是别的页签的）。
            // 与 ControlInput 对称，只是方向相反；页面卸载时不撤 —— 撤了会让「刚跑完的查询」
            // 在用户切页签回来后连最后一条 Eval 都执行不了。
            _viewModel.CommandHost = this;
        }

        if (_viewModel is not null && IsLoaded)
        {
            // 未加载时不订阅：页签卸载后视图可能先于 DataContext 释放，
            // 订阅会让 ViewModel 反向持有视图；Loaded 时会补上。
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        RefreshAuxiliaryTexts();
        MaybeLoadInspection();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(QueryTabViewModel.ExpressionTreeText):
            case nameof(QueryTabViewModel.SqlText):
                RefreshAuxiliaryTexts();
                break;
            case nameof(QueryTabViewModel.Inspection):
            case nameof(QueryTabViewModel.NativeInspection):
                MaybeLoadInspection();
                break;
            case nameof(QueryTabViewModel.IsDebugging):
                if (_viewModel?.IsDebugging == true)
                {
                    if (_activeTab != "debug")
                    {
                        DebugTab.IsChecked = true;
                    }
                }
                else if (_viewModel is { DebugSessionRan: false } && _activeTab == "debug")
                {
                    // 会话根本没启动成功（编译/适配器错误），回到结果页展示错误而不是留一个空白调试页。
                    ResultsTab.IsChecked = true;
                }

                break;
        }
    }

    /// <summary>绑定源是 ObservableCollection；直接按只读列表遍历，避免每次刷新都整体拷贝。</summary>
    private IReadOnlyList<ResultChunk> CurrentChunks() =>
        Chunks as IReadOnlyList<ResultChunk>
        ?? Chunks?.Cast<ResultChunk>().ToArray()
        ?? Array.Empty<ResultChunk>();

}
