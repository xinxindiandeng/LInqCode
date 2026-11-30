using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LinqCode.UI.Shell;

// 工具栏下拉：连接选择清空、助手菜单（ItemsSource 由视图模型提供）、连接菜单弹层开合。
public partial class MainWindow
{

    private void OnClearConnectionClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SelectedConnection = null;
        }
    }

    private void OnAssistantsMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        menu.ItemsSource = viewModel.ToolMenuItems;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnConnectionMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        ConnectionMenuPopup.PlacementTarget = button;
        ConnectionMenuPopup.IsOpen = !ConnectionMenuPopup.IsOpen;
    }

    private void OnConnectionMenuActionClick(object sender, RoutedEventArgs e) =>
        ConnectionMenuPopup.IsOpen = false;
}