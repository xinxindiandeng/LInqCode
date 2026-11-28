using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 表数据编辑：分页加载，行改动在内存里累积，保存时按删/改/增顺序落库。
/// </summary>
public partial class TableDataWindow : Window
{
    private const int PageSize = 100;

    private readonly ITableDataService _service = null!;
    private readonly string _connectionString = string.Empty;
    private readonly string _tableName = string.Empty;
    private readonly BulkObservableCollection<TableRowModel> _rows = [];
    private readonly List<TableRowModel> _deleted = [];

    private TableSchemaInfo? _schema;
    private int _offset;
    private int _total;
    private bool _busy;
    private bool _closeConfirmed;

    public TableDataWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
        Opened += async (_, _) => await ReloadAsync(0).ConfigureAwait(true);
    }

    public TableDataWindow(ITableDataService service, string connectionString, string tableName)
        : this()
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _connectionString = connectionString;
        _tableName = tableName;

        Title = L.Format("Dialog.TableData.Title", tableName);
        TitleText.Text = tableName;
        RowsGrid.ItemsSource = _rows;
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private bool IsDirty => _deleted.Count > 0 || _rows.Any(row => row.State != TableRowState.Unchanged);

    private async Task ReloadAsync(int offset)
    {
        if (_busy)
        {
            return;
        }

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
            if (_total == 0 && _offset > 0)
            {
                _busy = false;
                SetBusy(false);
                await ReloadAsync(0).ConfigureAwait(true);
                return;
            }

            _deleted.Clear();
            _rows.ReplaceAll(page.Rows.Select(row => new TableRowModel(row.Values, row.Key)).ToArray());

            BuildColumns(schema);
            RowsGrid.IsReadOnly = !schema.IsEditable;
            ReadOnlyHint.IsVisible = !schema.IsEditable;
            SetStatus(L.Format(
                "Grid.PageOfTotal",
                _total == 0 ? 0 : _offset + 1,
                _offset + page.Rows.Count,
                _total));
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Dialog.TableData.LoadFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private void BuildColumns(TableSchemaInfo schema)
    {
        RowsGrid.Columns.Clear();
        for (var index = 0; index < schema.Columns.Count; index++)
        {
            var column = schema.Columns[index];
            RowsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Name,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 80,
                IsReadOnly = !schema.IsEditable ||
                    column.DataType.Contains("BLOB", StringComparison.OrdinalIgnoreCase),
                Binding = new Binding($"[{index}]")
                {
                    Mode = BindingMode.TwoWay,
                    Converter = TableValueConverter.Instance,
                },
            });
        }

        EmptyText.Text = L["Grid.NoData"];
        EmptyText.IsVisible = _rows.Count == 0;
    }

    private void UpdateChrome()
    {
        var editable = _schema?.IsEditable == true && !_busy;
        AddRowButton.IsEnabled = editable;
        DeleteRowButton.IsEnabled = editable;
        SaveButton.IsEnabled = editable;
        PreviousButton.IsEnabled = !_busy && _offset > 0;
        NextButton.IsEnabled = !_busy && _offset + PageSize < _total;
        EmptyText.IsVisible = _rows.Count == 0;

        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        PageText.Text = L.Format("Dialog.TableData.PageIndex", _offset / PageSize + 1, pages);
    }

    private void SetBusy(bool busy) =>
        Cursor = new Cursor(busy ? StandardCursorType.Wait : StandardCursorType.Arrow);

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = ResolveBrush(error ? "ErrorBrush" : "MutedForegroundBrush");
    }

    private IBrush? ResolveBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : null;

    private void OnAddRowClick(object? sender, RoutedEventArgs e)
    {
        if (_schema is null || _busy || !_schema.IsEditable)
        {
            return;
        }

        var row = new TableRowModel(new object?[_schema.Columns.Count], null, TableRowState.Added);
        _rows.Add(row);
        RowsGrid.SelectedItem = row;
        RowsGrid.ScrollIntoView(row, RowsGrid.Columns.FirstOrDefault());
        RowsGrid.CurrentColumn = RowsGrid.Columns.FirstOrDefault();
        RowsGrid.BeginEdit();
        UpdateChrome();
    }

    private async void OnDeleteRowClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || !_schema?.IsEditable == true || RowsGrid.SelectedItem is not TableRowModel row)
        {
            return;
        }

        var confirm = new ConfirmDialog(
            L["App.Title"],
            L["Dialog.TableData.DeleteRowPrompt"],
            L["Dialog.TableData.DeleteRow"]);
        if (await confirm.ShowDialog<bool>(this).ConfigureAwait(true) != true)
        {
            return;
        }

        if (row.State == TableRowState.Added)
        {
            _rows.Remove(row);
        }
        else
        {
            _deleted.Add(row);
            _rows.Remove(row);
        }

        UpdateChrome();
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_schema is null || _busy || !_schema.IsEditable)
        {
            return;
        }

        RowsGrid.CommitEdit();
        var modified = _rows.Where(row => row.State == TableRowState.Modified).ToArray();
        var added = _rows.Where(row => row.State == TableRowState.Added).ToArray();
        var deleted = _deleted.ToArray();
        if (modified.Length == 0 && added.Length == 0 && deleted.Length == 0)
        {
            SetStatus(L["Schema.RowsSaved"]);
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            foreach (var row in deleted)
            {
                await _service.DeleteRowAsync(_connectionString, _tableName, RequireKey(row))
                    .ConfigureAwait(true);
            }

            foreach (var row in modified)
            {
                await _service.UpdateRowAsync(_connectionString, _tableName, RequireKey(row), row.Snapshot())
                    .ConfigureAwait(true);
            }

            foreach (var row in added)
            {
                await _service.InsertRowAsync(_connectionString, _tableName, row.Snapshot())
                    .ConfigureAwait(true);
            }

            _busy = false;
            SetBusy(false);
            await ReloadAsync(_offset).ConfigureAwait(true);
            SetStatus(L["Schema.RowsSaved"]);
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Dialog.TableData.SaveFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private object RequireKey(TableRowModel row) =>
        row.Key ?? throw new InvalidOperationException(L["Dialog.TableData.KeyRequired"]);

    private async void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || !await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        await ReloadAsync(_offset).ConfigureAwait(true);
    }

    private async void OnPreviousClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _offset <= 0 || !await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        await ReloadAsync(Math.Max(0, _offset - PageSize)).ConfigureAwait(true);
    }

    private async void OnNextClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _offset + PageSize >= _total || !await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        await ReloadAsync(_offset + PageSize).ConfigureAwait(true);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !IsDirty)
        {
            return;
        }

        e.Cancel = true;
        if (!await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        _closeConfirmed = true;
        Close();
    }

    private Task<bool> ConfirmDiscardAsync()
    {
        if (!IsDirty)
        {
            return Task.FromResult(true);
        }

        return new ConfirmDialog(
                L["App.Title"],
                L["Dialog.TableData.DiscardPrompt"],
                L["Dialog.TableData.Close"])
            .ShowDialog<bool>(this);
    }

    private sealed class LocalizedText
    {
        public string this[string key] => Loc?[key] ?? key;

        public string Format(string key, params object[] args) =>
            Loc?.Format(key, args) ?? key;
    }

    private static readonly LocalizedText L = new();
}