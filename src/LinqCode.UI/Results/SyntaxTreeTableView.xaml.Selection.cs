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
    // 选中联动：表格选中 ↔ 图节点选中，双击跳到源码位置。
    private void OnRowSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rebuilding)
        {
            return;
        }

        var node = RowsList.SelectedItem as SyntaxRowView;
        _selectedIndex = node?.Row.Index;
        ShowSelection(node);
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowsList.SelectedItem is not SyntaxRowView { Row.HasChildren: true } node)
        {
            return;
        }

        ToggleExpanded(node.Row.Index);
    }

    private void OnGraphNodeActivated(object? sender, SyntaxGraphNodeEventArgs e) => SelectRow(e.RowIndex);

    private void OnGraphNodeToggled(object? sender, SyntaxGraphNodeEventArgs e) => ToggleExpanded(e.RowIndex);
}
