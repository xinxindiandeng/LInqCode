using System.Collections;
using System.Data;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Grid;

public partial class GridView : UserControl
{
    // 分页：源或页大小变化就重头来，_loadVersion 丢弃过期结果；上一页/下一页与按钮可用性同片。
    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((GridView)d).Restart();

    private static void OnPageSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((GridView)d).Restart();

    private void Restart()
    {
        _pageOffset = 0;
        if (IsLoaded)
        {
            _ = LoadAsync();
        }
    }

    private void OnPreviousClick(object sender, RoutedEventArgs e)
    {
        if (_pageOffset <= 0)
        {
            return;
        }

        _pageOffset = Math.Max(0, _pageOffset - PageSize);
        _ = LoadAsync();
    }

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (!CanPageNext())
        {
            return;
        }

        _pageOffset += PageSize;
        _ = LoadAsync();
    }

    private bool CanPageNext() =>
        DataSource is not null
        && _pageItems.Count == PageSize
        && (_totalCount is not { } total || _pageOffset + _pageItems.Count < total);

    private async Task LoadAsync()
    {
        var version = ++_loadVersion;

        DataSource = null;
        _pageItems = [];
        _propertyCache.Clear();
        DataGrid.ItemsSource = null;
        DataGrid.Columns.Clear();
        EmptyText.Visibility = Visibility.Collapsed;

        var source = Source;
        if (source is null)
        {
            RowsText.Text = string.Empty;
            StatusText.Text = string.Empty;
            PageText.Text = string.Empty;
            PreviousButton.IsEnabled = false;
            NextButton.IsEnabled = false;
            EmptyText.Visibility = Visibility.Visible;
            return;
        }

        var dataSource = new GridDataSource(source);
        DataSource = dataSource;
        RowsText.Text = Loc("Grid.Loading");
        StatusText.Text = string.Empty;

        try
        {
            var columns = dataSource.InferColumns();
            var page = await dataSource.LoadPageAsync(_pageOffset, PageSize).ConfigureAwait(true);
            if (version != _loadVersion)
            {
                return;
            }

            _pageItems = page.Items;
            _totalCount = page.TotalCount;
            DataGrid.ItemsSource = BuildTable(columns, page.Items).DefaultView;
            BuildColumns(columns, page.Items.Count);

            // 截断时总数后面带 +：与 Arc 端 GridPager 同一口径，用户才知道后面还有。
            RowsText.Text = BuildRowsText(page.Items.Count, page.TotalCount, HasMore);

            UpdatePaging(page.Items.Count);
            EmptyText.Visibility = page.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (version != _loadVersion)
            {
                return;
            }

            RowsText.Text = string.Empty;
            StatusText.Text = ex.Message;
            PageText.Text = string.Empty;
            PreviousButton.IsEnabled = false;
            NextButton.IsEnabled = false;
        }
    }

    private void UpdatePaging(int count)
    {
        PageText.Text = BuildPageText(_pageOffset, count, _totalCount, HasMore);
        PreviousButton.IsEnabled = _pageOffset > 0;
        NextButton.IsEnabled = CanPageNext();
    }

    internal static string BuildRowsText(int count, int? total, bool hasMore)
    {
        var suffix = hasMore ? "+" : string.Empty;
        return total is { } totalCount
            ? Format("Grid.RowsOfTotal", count, totalCount.ToString(CultureInfo.InvariantCulture) + suffix)
            : Format("Grid.Rows", count.ToString(CultureInfo.InvariantCulture) + suffix);
    }

    internal static string BuildPageText(int offset, int count, int? total, bool hasMore)
    {
        var first = count == 0 ? 0 : offset + 1;
        var last = offset + count;
        var suffix = hasMore ? "+" : string.Empty;
        return total is { } totalCount
            ? Format("Grid.PageOfTotal", first, last, totalCount.ToString(CultureInfo.InvariantCulture) + suffix)
            : first == 0
                ? string.Empty
                : Format("Grid.PageRange", first, last.ToString(CultureInfo.InvariantCulture) + suffix);
    }
}
