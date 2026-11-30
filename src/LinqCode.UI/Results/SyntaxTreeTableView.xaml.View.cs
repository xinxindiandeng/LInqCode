using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class SyntaxTreeTableView : UserControl
{
    // 视图：路径面包屑、表格/图切换、缩放与适应、图区可见性。
    private void OnPathSegmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int rowIndex })
        {
            SelectRow(rowIndex);
        }
    }

    private void OnViewModeChecked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || sender is not FrameworkElement { Tag: string mode })
        {
            return;
        }

        SyntaxPaneLayout.Apply(mode, _panes);
    }

    private void OnZoomInClick(object sender, RoutedEventArgs e) => Graph.ZoomIn();

    private void OnZoomOutClick(object sender, RoutedEventArgs e) => Graph.ZoomOut();

    private void OnFitClick(object sender, RoutedEventArgs e) => Graph.FitToView();

    private void OnGraphZoomChanged(object? sender, EventArgs e) => UpdateZoomLabel();

    private void OnGraphHostVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // 关系图在表格模式下不参与布局，切回来时按当前视口重新自适应。
        if (GraphHost.Visibility == Visibility.Visible)
        {
            Graph.FitToView();
        }
    }
}
