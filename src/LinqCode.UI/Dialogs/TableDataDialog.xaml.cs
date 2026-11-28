using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Database;
using LinqCode.Localization;

namespace LinqCode.UI.Dialogs;

/// <summary>表数据编辑：分页加载，DataTable 暂存 RowState，保存时按增/改/删分别落库。</summary>
public partial class TableDataDialog : Window
{
    private const int PageSize = 100;
    private const string KeyColumn = "__key";

    private readonly ITableDataService _service;
    private readonly string _connectionString;
    private readonly string _tableName;
    private readonly ILocalizer _localizer;

    private DataTable? _table;
    private TableSchemaInfo? _schema;
    private int _offset;
    private int _total;
    private bool _busy;
    private bool _allowClose;

    public TableDataDialog(
        ITableDataService service,
        string connectionString,
        string tableName,
        ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(localizer);
        _service = service;
        _connectionString = connectionString;
        _tableName = tableName;
        _localizer = localizer;

        InitializeComponent();
        Title = localizer.Format("Dialog.TableData.Title", tableName);
        TitleText.Text = tableName;
        Loaded += async (_, _) => await ReloadAsync(0);
    }

    private async Task ReloadAsync(int offset)
    {
        _busy = true;
        SetBusy(true);
        try
        {
            var schema = await _service.GetTableAsync(_connectionString, _tableName).ConfigureAwait(true);
            var page = await _service.LoadRowsAsync(_connectionString, _tableName, offset, PageSize)
                .ConfigureAwait(true);

            _schema = schema;
            _offset = page.Offset;
            _total = page.TotalCount;
            BuildTable(schema, page);
            UpdateChrome();
            SetStatus(string.Format(
                CultureInfo.InvariantCulture,
                _localizer["Grid.PageOfTotal"],
                _total == 0 ? 0 : _offset + 1,
                _offset + page.Rows.Count,
                _total));
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Dialog.TableData.LoadFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private void BuildTable(TableSchemaInfo schema, TablePage page)
    {
        var table = new DataTable(_tableName) { Locale = CultureInfo.InvariantCulture };
        foreach (var column in schema.Columns)
        {
            table.Columns.Add(column.Name, typeof(object));
        }

        // 行标识不进表格列；放在隐藏列里随行移动到保存阶段。
        table.Columns.Add(KeyColumn, typeof(object));

        foreach (var row in page.Rows)
        {
            var values = new object?[schema.Columns.Count + 1];
            for (var index = 0; index < schema.Columns.Count; index++)
            {
                values[index] = row.Values[index] ?? DBNull.Value;
            }

            values[^1] = row.Key ?? DBNull.Value;
            table.Rows.Add(values);
        }

        table.AcceptChanges();
        _table = table;
        Grid.ItemsSource = table.DefaultView;
        Grid.IsReadOnly = !schema.IsEditable;

        Grid.Columns.Clear();
        foreach (var column in schema.Columns)
        {
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Name,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                Binding = new Binding($"[{EscapePath(column.Name)}]")
                {
                    Mode = BindingMode.TwoWay,
                    Converter = TableValueConverter.Instance,
                },
            });
        }
    }

    private void UpdateChrome()
    {
        var editable = _schema?.IsEditable == true && !_busy;
        ReadOnlyHint.Visibility = _schema?.IsEditable == false ? Visibility.Visible : Visibility.Collapsed;
        AddRowButton.IsEnabled = editable;
        DeleteRowButton.IsEnabled = editable;
        SaveButton.IsEnabled = editable;
        RefreshButton.IsEnabled = !_busy;
        PreviousButton.IsEnabled = !_busy && _offset > 0;
        NextButton.IsEnabled = !_busy && _offset + PageSize < _total;

        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        PageText.Text = _localizer.Format("Dialog.TableData.PageIndex", _offset / PageSize + 1, pages);
        EmptyText.Visibility = _table is { Rows.Count: 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetBusy(bool busy)
    {
        Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
    }

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? (Brush)FindResource("ErrorBrush")
            : (Brush)FindResource("MutedForegroundBrush");
    }

    private async void OnAddRowClick(object sender, RoutedEventArgs e)
    {
        if (_table is null || _busy)
        {
            return;
        }

        var row = _table.NewRow();
        foreach (DataColumn column in _table.Columns)
        {
            row[column] = DBNull.Value;
        }

        _table.Rows.Add(row);
        if (_table.DefaultView.Cast<DataRowView>().LastOrDefault() is { } added)
        {
            Grid.SelectedItem = added;
            Grid.ScrollIntoView(added);
            Grid.CurrentCell = new DataGridCellInfo(added, Grid.Columns[0]);
            Grid.BeginEdit();
        }

        UpdateChrome();
    }

    private void OnDeleteRowClick(object sender, RoutedEventArgs e)
    {
        if (_table is null || _busy || Grid.SelectedItems.Count == 0)
        {
            return;
        }

        if (MessageBox.Show(
                _localizer["Dialog.TableData.DeleteRowPrompt"],
                _localizer["App.Title"],
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        foreach (var row in Grid.SelectedItems.OfType<DataRowView>().ToArray())
        {
            _table.Rows.Remove(row.Row);
        }

        UpdateChrome();
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_table is null || _schema is null || _busy)
        {
            return;
        }

        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_table.GetChanges() is null)
        {
            SetStatus(_localizer["Schema.RowsSaved"]);
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            await SaveChangesAsync(_table, _schema).ConfigureAwait(true);
            await ReloadAsync(_offset).ConfigureAwait(true);
            SetStatus(_localizer["Schema.RowsSaved"]);
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Dialog.TableData.SaveFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private async Task SaveChangesAsync(DataTable table, TableSchemaInfo schema)
    {
        var deleted = table.Rows.Cast<DataRow>().Where(row => row.RowState == DataRowState.Deleted).ToArray();
        var modified = table.Rows.Cast<DataRow>().Where(row => row.RowState == DataRowState.Modified).ToArray();
        var added = table.Rows.Cast<DataRow>().Where(row => row.RowState == DataRowState.Added).ToArray();

        foreach (var row in deleted)
        {
            await _service.DeleteRowAsync(
                _connectionString,
                _tableName,
                KeyOf(row, DataRowVersion.Original)).ConfigureAwait(true);
        }

        foreach (var row in modified)
        {
            await _service.UpdateRowAsync(
                _connectionString,
                _tableName,
                KeyOf(row, DataRowVersion.Current),
                ValuesOf(row, schema)).ConfigureAwait(true);
        }

        foreach (var row in added)
        {
            await _service.InsertRowAsync(
                _connectionString,
                _tableName,
                ValuesOf(row, schema)).ConfigureAwait(true);
        }
    }

    private object KeyOf(DataRow row, DataRowVersion version)
    {
        var key = row[KeyColumn, version];
        return key is null or DBNull
            ? throw new InvalidOperationException(_localizer["Dialog.TableData.KeyRequired"])
            : key;
    }

    private static object?[] ValuesOf(DataRow row, TableSchemaInfo schema)
    {
        var values = new object?[schema.Columns.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = row[index] is DBNull ? null : row[index];
        }

        return values;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !ConfirmDiscard())
        {
            return;
        }

        await ReloadAsync(_offset);
    }

    private async void OnPreviousClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _offset == 0 || !ConfirmDiscard())
        {
            return;
        }

        await ReloadAsync(Math.Max(0, _offset - PageSize));
    }

    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _offset + PageSize >= _total || !ConfirmDiscard())
        {
            return;
        }

        await ReloadAsync(_offset + PageSize);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => TryClose();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && IsDirty() && !ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
    }

    private void TryClose()
    {
        if (IsDirty() && !ConfirmDiscard())
        {
            return;
        }

        _allowClose = true;
        Close();
    }

    private bool IsDirty() => _table?.GetChanges() is not null;

    private bool ConfirmDiscard() =>
        !IsDirty() ||
        MessageBox.Show(
            _localizer["Dialog.TableData.DiscardPrompt"],
            _localizer["App.Title"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>DataGrid 索引器路径里 <c>]</c> 是分隔符，需要按 WPF 规则转义。</summary>
    private static string EscapePath(string name) =>
        name.Replace("^", "^^", StringComparison.Ordinal).Replace("]", "^]", StringComparison.Ordinal);
}