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
    // 行：快照载入 → 索引重建 → 可见行过滤 → 展开/选中。展开集合与可见行列表必须一起改。
    private void LoadSnapshot()
    {
        _index = new SyntaxTreeIndex(Snapshot);
        _selectedIndex = null;
        _expanded.Clear();

        if (!_index.IsEmpty)
        {
            // 与参考程序一致：首次打开时整棵树展开，用户再按需折叠。
            foreach (var row in _index.Rows)
            {
                if (row.HasChildren)
                {
                    _expanded.Add(row.Index);
                }
            }
        }

        EmptyText.Visibility = _index.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        TruncatedBar.Visibility = _index.Truncated ? Visibility.Visible : Visibility.Collapsed;
        SearchInput.Text = string.Empty;
        _searchTimer.Stop();
        UpdateSummary();
        RebuildRows();
    }

    private void RebuildRows()
    {
        var rows = _index.Flatten(_expanded, IsRowVisible, SearchInput.Text);
        var visible = new List<SyntaxRowView>(rows.Count);
        foreach (var row in rows)
        {
            visible.Add(new SyntaxRowView(row, _expanded.Contains(row.Index)));
        }

        _visible = visible;
        _rebuilding = true;
        try
        {
            RowsList.ItemsSource = visible;
        }
        finally
        {
            _rebuilding = false;
        }

        RebuildGraph(rows);

        if (_selectedIndex is not { } selected)
        {
            ShowSelection(null);
            return;
        }

        var keep = visible.Find(item => item.Row.Index == selected);
        if (keep is null)
        {
            _selectedIndex = null;
            ShowSelection(null);
            return;
        }

        RowsList.SelectedItem = keep;
        RowsList.ScrollIntoView(keep);
        ShowSelection(keep);
    }

    private void RebuildGraph(IReadOnlyList<SyntaxRow> rows)
    {
        Graph.SetScene(_index.BuildGraph(rows, _expanded));
        GraphTitle.Text = _index.IsEmpty ? string.Empty : _index.Rows[0].DisplayKind;
        Graph.SelectedRowIndex = _selectedIndex ?? -1;
        UpdateZoomLabel();
    }

    private bool IsRowVisible(SyntaxRow row) => row.IsTrivia
        ? TriviaCheck.IsChecked == true
        : row.IsToken
            ? TokensCheck.IsChecked == true
            : NodesCheck.IsChecked == true;

    private void ToggleExpanded(int rowIndex)
    {
        if (!_expanded.Remove(rowIndex))
        {
            _expanded.Add(rowIndex);
        }

        RebuildRows();
    }

    private void SelectRow(int rowIndex)
    {
        var item = _visible.Find(view => view.Row.Index == rowIndex);
        if (item is null)
        {
            return;
        }

        _selectedIndex = rowIndex;
        RowsList.SelectedItem = item;
        RowsList.ScrollIntoView(item);
        ShowSelection(item);
    }

    private void ShowSelection(SyntaxRowView? node)
    {
        var visible = node is not null;
        InspectorPrompt.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        InspectorList.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        InspectorList.ItemsSource = node is null ? null : SyntaxDetail.BuildProperties(node.Row);
        PathList.ItemsSource = node is null ? null : SyntaxDetail.BuildPath(_index, node.Row.Index);
        Graph.SelectedRowIndex = node?.Row.Index ?? -1;

        SpanSelected?.Invoke(
            this,
            node is null
                ? SyntaxSpanSelection.None
                : new SyntaxSpanSelection(node.Row.Start, node.Row.Length, node.Row.DisplayKind));
    }

    private void UpdateSummary()
    {
        var stats = _index.GetStats();
        SummaryText.Text = LocalizationHub.Current?.Format(
                "Results.Syntax.Summary", stats.Nodes, stats.Tokens, stats.Trivia)
            ?? FormattableString.Invariant(
                $"{stats.Nodes} nodes · {stats.Tokens} tokens · {stats.Trivia} trivia");
    }

    private void UpdateZoomLabel() =>
        ZoomText.Text = Math.Round(Graph.Zoom * 100, MidpointRounding.AwayFromZero)
            .ToString(CultureInfo.InvariantCulture) + "%";
}
