using System.ComponentModel;
using System.Windows.Controls;

namespace LinqCode.UI.Grid;

public partial class GridView
{
    private int? _sortColumnIndex;
    private bool _sortDescending;

    private void OnGridSorting(object? sender, DataGridSortingEventArgs e)
    {
        // 接管默认排序：默认只排当前页的视图，翻页就丢顺序；整表排序要在数据源上做。
        e.Handled = true;
        if (DataSource is null || e.Column is null)
        {
            return;
        }

        var sourceIndex = DataGrid.Columns.IndexOf(e.Column);
        if (sourceIndex < 0 || !DataSource.CanSort)
        {
            return;
        }

        var descending = _sortColumnIndex == sourceIndex && !_sortDescending;
        var sorted = DataSource.SortBy(sourceIndex, descending);
        if (sorted is null)
        {
            return;
        }

        _sortColumnIndex = sourceIndex;
        _sortDescending = descending;
        DataSource = new GridDataSource(sorted);
        foreach (var column in DataGrid.Columns)
        {
            column.SortDirection = null;
        }

        e.Column.SortDirection = descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        _pageOffset = 0;
        _ = LoadAsync();
    }

    private void ResetSortState()
    {
        _sortColumnIndex = null;
        _sortDescending = false;
        foreach (var column in DataGrid.Columns)
        {
            column.SortDirection = null;
        }
    }
}
