using System.Windows;

namespace LinqCode.UI.Shell;

// 结果区代理：菜单命令落到「当前页签的那一份 ResultsView」，分屏时取主（左/上）那份。
public partial class MainWindow
{

    private void OnShowGridClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { SelectedTab: { } tab })
        {
            tab.ResultsPanelEnabled = true;
        }

        FindDescendant<Results.ResultsView>(DocumentTabs)?.ShowResults();
    }

    /// <summary>当前文档的结果区；分屏时返回主（左/上）那一份。</summary>
    internal Results.ResultsView? ActiveResultsView() => FindDescendant<Results.ResultsView>(DocumentTabs);

    /// <summary>把一条滚动命令交给当前结果区（视图菜单「滚动结果」子菜单的唯一入口）。</summary>
    internal void ScrollResults(LinqCode.Core.Results.ResultScrollAction action) =>
        ActiveResultsView()?.ScrollResults(action);

    /// <summary>滚到编辑器光标行对应的结果块（「从编辑器滚动结果」）。</summary>
    internal void ScrollResultsToEditorLine()
    {
        if (FindActiveEditor() is not { } editor)
        {
            return;
        }

        ActiveResultsView()?.ScrollToSourceLine(editor.CaretLine);
    }

    /// <summary>
    /// 改当前标签的结果折叠层级（视图菜单「折叠结果嵌套层级」的唯一入口）。
    /// </summary>
    /// <remarks>
    /// 写视图模型而不是直接写 <see cref="Results.ResultsView.NestingLevel"/>：菜单勾选态绑的是
    /// <c>SelectedTab.ResultsNestingLevel</c>，只改依赖属性会绕开它，界面和真实状态立刻分叉。
    /// </remarks>
    internal void SetResultsNestingLevel(int level)
    {
        if (DataContext is MainViewModel { SelectedTab: { } tab })
        {
            tab.ResultsNestingLevel = LinqCode.Core.Results.ResultNesting.Clamp(level);
        }
    }

    private Results.ResultsFloatingWindow? _floatingResults;

    /// <summary>视图菜单「取消停靠到第二显示器」：开/关结果区镜像窗口，再点一次收回。</summary>
    internal void ToggleResultsFloating()
    {
        if (_floatingResults is not null)
        {
            _floatingResults.Close();
            return;
        }

        if (DataContext is not MainViewModel { SelectedTab: { } tab })
        {
            return;
        }

        _floatingResults = new Results.ResultsFloatingWindow(tab) { Owner = this };
        _floatingResults.Closed += (_, _) => _floatingResults = null;
        _floatingResults.Show();
    }
}