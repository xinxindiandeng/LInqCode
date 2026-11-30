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
    // 搜索与过滤：复选框与搜索框都落到同一次重建（带延迟定时器）。
    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        RebuildRows();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchInput.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || SearchInput.Text.Length == 0)
        {
            return;
        }

        SearchInput.Clear();
        e.Handled = true;
    }
}
