using System.Windows;
using System.Windows.Data;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Results;

/// <summary>把结果区镜像到第二显示器的独立窗口：与主窗口共用同一个标签的结果集合，不复制数据。</summary>
/// <remarks>
/// ponytail: 这里没有 WinForms 的 <c>Screen</c> 枚举，第二屏位置靠 <see cref="SystemParameters"/>
/// 的虚拟桌面与主屏尺寸估算，只覆盖「主屏右侧外接一块屏」这一种最常见排布。
/// 更复杂的多屏拓扑（上/左接屏、缩放不一致）等真需要时再接 <c>System.Windows.Forms.Screen</c> 或 WMI。
/// </remarks>
internal sealed class ResultsFloatingWindow : Window
{
    public ResultsFloatingWindow(QueryTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);

        Title = tab.Title;
        Width = 900;
        Height = 700;

        // 三个依赖属性都绑到同一个标签视图模型：主窗口里的结果区一变，这里跟着变。
        var view = new ResultsView();
        view.SetBinding(ResultsView.ChunksProperty, new Binding(nameof(QueryTabViewModel.Chunks)) { Source = tab });
        view.SetBinding(
            ResultsView.NestingLevelProperty,
            new Binding(nameof(QueryTabViewModel.ResultsNestingLevel)) { Source = tab });
        view.SetBinding(ResultsView.IsRunningProperty, new Binding(nameof(QueryTabViewModel.IsRunning)) { Source = tab });
        Content = view;

        var secondScreenLeft = SystemParameters.VirtualScreenLeft + SystemParameters.PrimaryScreenWidth;
        var virtualScreenRight = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
        if (secondScreenLeft < virtualScreenRight)
        {
            Left = secondScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
        }
        else
        {
            // 只有一块屏：居中显示，免得窗口落在看不见的坐标上。
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }
}
