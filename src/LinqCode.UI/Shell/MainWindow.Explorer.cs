using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

// 示例/脚本树：双击打开，右键「打开并运行」（菜单项在代码里建，文件夹与空节点不弹）。
public partial class MainWindow
{

    private void OnExplorerDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ExplorerTree.SelectedItem is ExplorerNode { Path: { } path } &&
            DataContext is MainViewModel viewModel)
        {
            viewModel.OpenFile(path);
        }
    }

    /// <summary>示例/脚本树的右键菜单：打开并运行。菜单项在代码里建，见 <see cref="OnExplorerContextMenuOpening"/>。</summary>
    private ContextMenu CreateExplorerContextMenu()
    {
        var openAndRun = new MenuItem
        {
            Header = LocalizationHub.Current?["Explorer.OpenAndRun"] ?? "打开并运行",
        };
        openAndRun.Click += OnExplorerOpenAndRunClick;

        return new ContextMenu
        {
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 12,
            Items = { openAndRun },
        };
    }

    /// <summary>右键先选中被点的节点；文件夹与空节点不弹菜单（它们没有可运行的脚本体）。</summary>
    private void OnExplorerContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(ExplorerTree, source) is not TreeViewItem container ||
            container.DataContext is not ExplorerNode { IsFolder: false, Path: not null })
        {
            e.Handled = true;
            return;
        }

        container.IsSelected = true;
    }

    private void OnExplorerOpenAndRunClick(object sender, RoutedEventArgs e)
    {
        if (ExplorerTree.SelectedItem is ExplorerNode { Path: { } path } &&
            DataContext is MainViewModel viewModel)
        {
            viewModel.OpenAndRun(path);
        }
    }
}