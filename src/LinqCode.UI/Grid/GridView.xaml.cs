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
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source),
        typeof(IEnumerable),
        typeof(GridView),
        new PropertyMetadata(null, OnSourceChanged));

    public static readonly DependencyProperty PageSizeProperty = DependencyProperty.Register(
        nameof(PageSize),
        typeof(int),
        typeof(GridView),
        new PropertyMetadata(500, OnPageSizeChanged));

    private readonly Dictionary<(Type Type, string Name), PropertyInfo> _propertyCache = [];
    private IReadOnlyList<object?> _pageItems = [];
    private int _loadVersion;
    private int _pageOffset;
    private int? _totalCount;

    public GridView()
    {
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopySelection()));
        Loaded += (_, _) =>
        {
            if (Source is not null && DataGrid.ItemsSource is null)
            {
                _ = LoadAsync();
            }
        };
    }

    public IEnumerable? Source
    {
        get => (IEnumerable?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public int PageSize
    {
        get => (int)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    public GridDataSource? DataSource { get; private set; }

    /// <summary>复制当前选中行；无选中行时复制当前页。</summary>
    public void CopySelection()
    {
        if (DataSource is null)
        {
            return;
        }

        try
        {
            Clipboard.SetText(DataSource.CopyRows(GetSelectedOrPageItems()));
            StatusText.Text = Loc("Grid.Copied");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private List<object?> GetSelectedOrPageItems()
    {
        var items = DataGrid.SelectedItems
            .Cast<object>()
            .Select(item => DataGrid.Items.IndexOf(item))
            .Where(index => index >= 0 && index < _pageItems.Count)
            .OrderBy(index => index)
            .Select(index => _pageItems[index])
            .ToList();

        if (items.Count == 0)
        {
            items.AddRange(_pageItems);
        }

        return items;
    }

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

            RowsText.Text = page.TotalCount is { } total
                ? Format("Grid.RowsOfTotal", page.Items.Count, total)
                : Format("Grid.Rows", page.Items.Count);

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
        var first = count == 0 ? 0 : _pageOffset + 1;
        var last = _pageOffset + count;
        PageText.Text = _totalCount is { } total
            ? Format("Grid.PageOfTotal", first, last, total)
            : first == 0
                ? string.Empty
                : Format("Grid.PageRange", first, last);

        PreviousButton.IsEnabled = _pageOffset > 0;
        NextButton.IsEnabled = CanPageNext();
    }

    private void BuildColumns(IReadOnlyList<GridColumn> columns, int rowCount)
    {
        DataGrid.Columns.Clear();
        var width = rowCount <= 200 ? DataGridLength.Auto : new DataGridLength(140);
        for (var index = 0; index < columns.Count; index++)
        {
            DataGrid.Columns.Add(new DataGridTextColumn
            {
                Header = columns[index].Name,
                Binding = new Binding($"[{index}]"),
                Width = width,
                MinWidth = 56,
                MaxWidth = 520,
            });
        }
    }

    private DataTable BuildTable(IReadOnlyList<GridColumn> columns, IReadOnlyList<object?> items)
    {
        var table = new DataTable { Locale = CultureInfo.CurrentCulture };
        for (var index = 0; index < columns.Count; index++)
        {
            table.Columns.Add("c" + index.ToString(CultureInfo.InvariantCulture), typeof(object));
        }

        foreach (var item in items)
        {
            var cells = new object?[columns.Count];
            for (var index = 0; index < columns.Count; index++)
            {
                cells[index] = item is null ? null : ReadCell(item, columns[index].Name);
            }

            table.Rows.Add(cells);
        }

        return table;
    }

    private object? ReadCell(object item, string columnName)
    {
        if (item is IDictionary dictionary)
        {
            return dictionary.Contains(columnName) ? dictionary[columnName] : null;
        }

        var type = item.GetType();
        if (IsSimple(type))
        {
            return item;
        }

        // 单元格级反射查找缓存在实例上：换数据源即失效，避免旧程序集的类型被长期持有。
        var key = (type, columnName);
        if (!_propertyCache.TryGetValue(key, out var property))
        {
            property = type.GetProperty(columnName, BindingFlags.Public | BindingFlags.Instance);
            if (property is null)
            {
                return null;
            }

            _propertyCache[key] = property;
        }

        return property.GetValue(item);
    }

    private static bool IsSimple(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type == typeof(string)
        || type == typeof(decimal)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(TimeSpan)
        || type == typeof(Guid);

    private void OnCopyClick(object sender, RoutedEventArgs e) => CopySelection();

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (DataSource is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc("Grid.ExportCsv"),
            FileName = "results.csv",
            DefaultExt = ".csv",
            Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(
                dialog.FileName,
                DataSource.ToCsv(GetSelectedOrPageItems()),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            StatusText.Text = Loc("Grid.Exported");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private static string Loc(string key) => LocalizationHub.Current?[key] ?? key;

    private static string Format(string key, params object[] args) =>
        LocalizationHub.Current?.Format(key, args)
        ?? string.Format(CultureInfo.InvariantCulture, key, args);
}
