using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Schema;

public partial class SchemaTreeView : UserControl
{
    // 命令：管理连接、右键菜单、编辑数据、建/改名/删表、刷新。
    private void OnManageClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button)
        {
            return;
        }

        ManageNewTableMenuItem.IsEnabled = SelectedConnection is not null;
        // 表管理需要一张选中的表；树里没选中表时置灰，避免打开窗口后没有可管理的目标。
        ManageTableManagerMenuItem.IsEnabled = (SchemaTree.SelectedItem as SchemaTreeItem)?.Kind
            is SchemaNodeKind.Table or SchemaNodeKind.View;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnTreeContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(SchemaTree, source) is not TreeViewItem container ||
            container.DataContext is not SchemaTreeItem item)
        {
            e.Handled = true;
            return;
        }

        container.IsSelected = true;
        var isTable = item.Kind == SchemaNodeKind.Table;
        var isData = item.Kind is SchemaNodeKind.Table or SchemaNodeKind.View;
        EditDataMenuItem.Visibility = isData ? Visibility.Visible : Visibility.Collapsed;
        RenameTableMenuItem.Visibility = isTable ? Visibility.Visible : Visibility.Collapsed;
        DropTableMenuItem.Visibility = isTable ? Visibility.Visible : Visibility.Collapsed;
        NewTableMenuItem.Visibility = SelectedConnection is not null ? Visibility.Visible : Visibility.Collapsed;
        // 数据库管理看整库（任何节点上都可用），表管理直达右键的那张表。
        var hasConnection = SelectedConnection is not null;
        ManagerSeparator.Visibility = hasConnection ? Visibility.Visible : Visibility.Collapsed;
        TableManagerMenuItem.Visibility = isData && hasConnection ? Visibility.Visible : Visibility.Collapsed;
        TableSeparator.Visibility = isTable ? Visibility.Visible : Visibility.Collapsed;

        // 重命名 / 复位名称 / 复制数据库名只对连接根本身有意义：表节点上改名会让人以为在改表。
        var isConnection = item.Kind == SchemaNodeKind.Connection;
        ConnectionSeparator.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
        RenameConnectionMenuItem.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
        ResetConnectionNameMenuItem.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
        CopyDatabaseNameMenuItem.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEditDataClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.EditData);

    private void OnNewTableClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.NewTable);

    private void OnDatabaseManagerClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.OpenDatabaseManager);

    private void OnTableManagerClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.OpenTableManager);

    private void OnRenameTableClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.RenameTable);

    private void OnDropTableClick(object sender, RoutedEventArgs e) =>
        RaiseCommand(SchemaCommandKind.DropTable);

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();
}
