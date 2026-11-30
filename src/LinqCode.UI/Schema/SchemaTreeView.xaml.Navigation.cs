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
    // 导航：选中同步、双击与回车激活、键盘处理。
    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is SchemaTreeItem item && SelectedConnection?.Id != item.Connection.Id)
        {
            SelectedConnection = item.Connection;
        }
    }

    private void OnTreeDoubleClick(object sender, MouseButtonEventArgs e) => ActivateSelected();

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ActivateSelected();
        }
    }

    private void ActivateSelected()
    {
        if (SchemaTree.SelectedItem is not SchemaTreeItem item)
        {
            return;
        }

        if (item.Kind is SchemaNodeKind.Connection or SchemaNodeKind.Folder)
        {
            item.IsExpanded = !item.IsExpanded;
            return;
        }

        if (item.Kind is SchemaNodeKind.Table or SchemaNodeKind.View or SchemaNodeKind.Column
            or SchemaNodeKind.StoredProcedure or SchemaNodeKind.Function)
        {
            NodeActivated?.Invoke(this, item.Node);
        }
    }
}
