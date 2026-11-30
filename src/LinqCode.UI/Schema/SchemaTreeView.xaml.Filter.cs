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
    // 过滤：搜索框 → 延迟定时器 → 树裁剪 → 空态提示。四段是一次完整交互。
    private void ApplyFilter()
    {
        var query = SearchBox.Text;
        _roots.Clear();
        foreach (var root in _loadedRoots)
        {
            var filtered = root.Filter(query);
            if (filtered is not null)
            {
                _roots.Add(filtered);
            }
        }

        UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        if (_roots.Count > 0)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            return;
        }

        var hasConnections = Connections is not null && Connections.Cast<object>().Any();
        EmptyHint.Visibility = hasConnections ? Visibility.Collapsed : Visibility.Visible;
        if (!hasConnections)
        {
            EmptyText.Text = LocalizationHub.Current?["Schema.NoConnection"] ?? "No connection";
        }
        else if (!string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            EmptyText.Text = LocalizationHub.Current?["Schema.NoMatches"] ?? "No matches";
        }
        else if (_loaded)
        {
            EmptyText.Text = LocalizationHub.Current?["Explorer.EmptyFolder"] ?? "(empty)";
        }
        else
        {
            EmptyText.Text = LocalizationHub.Current?["Schema.Loading"] ?? "Loading...";
        }

        EmptyState.Visibility = Visibility.Visible;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        _searchTimer.Stop();
        ApplyFilter();
        SearchBox.Focus();
    }

    private void OnSearchToggleChanged(object sender, RoutedEventArgs e)
    {
        var show = SearchToggle.IsChecked == true;
        SearchPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            SearchBox.Focus();
        }
        else if (!string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = string.Empty;
            _searchTimer.Stop();
            ApplyFilter();
        }
    }
}
