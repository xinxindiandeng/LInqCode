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
    // 展开/折叠：全部展开、全部折叠、单个展开器。
    private void OnExpandAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in _index.Rows)
        {
            if (row.HasChildren && IsRowVisible(row))
            {
                _expanded.Add(row.Index);
            }
        }

        RebuildRows();
    }

    private void OnCollapseAllClick(object sender, RoutedEventArgs e)
    {
        _expanded.Clear();
        RebuildRows();
    }

    private void OnExpanderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: SyntaxRowView node })
        {
            return;
        }

        ToggleExpanded(node.Row.Index);
    }
}
