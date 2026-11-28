using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 数据库管理：左边是这个库里的表，右边是选中表的前若干行预览，底部是建表/改名/删表/改数据。
/// </summary>
/// <remarks>
/// 与 <see cref="TableDataWindow"/> 的分工：那边是「一张表里的行」，这边是「一个库里的表」。
/// 数据操作全部经 <see cref="ITableDataService"/>，界面不拼 SQL；非 SQLite 驱动在这里只做只读提示，
/// 因为驱动层目前只发布了 SQLite 的表级服务。
/// </remarks>
public partial class DatabaseManagerWindow : Window
{
    private const int PreviewRows = 100;

    private readonly ArcConnectionService? _connections;
    private readonly ITableDataService? _tableData;
    private readonly ObservableCollection<DatabaseTableItem> _tables = [];
    private readonly BulkObservableCollection<TableRowModel> _preview = [];

    private string? _connectionString;
    private bool _busy;

    /// <summary>打开时要定位到的表；右键「表管理」直达具体表，普通打开为空。</summary>
    private readonly string? _initialTable;

    public DatabaseManagerWindow()
    {
        InitializeComponent();
        TableList.ItemsSource = _tables;
        PreviewGrid.ItemsSource = _preview;
    }

    public DatabaseManagerWindow(
        ArcConnectionService connections,
        ITableDataService tableData,
        ArcConnection? initial = null,
        string? initialTable = null)
        : this()
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(tableData);
        _connections = connections;
        _tableData = tableData;
        _initialTable = initialTable;

        ConnectionBox.ItemsSource = connections.Connections;
        ConnectionBox.SelectedItem = initial ?? connections.Connections.FirstOrDefault();
        Opened += async (_, _) => await ReloadAsync().ConfigureAwait(true);
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private ArcConnection? SelectedConnection => ConnectionBox.SelectedItem as ArcConnection;

    private DatabaseTableItem? SelectedTable => TableList.SelectedItem as DatabaseTableItem;

    /// <summary>换库或刷新：读表清单，再逐表补行数。</summary>
    private async Task ReloadAsync()
    {
        if (_busy || _tableData is null || _connections is null)
        {
            return;
        }

        _tables.Clear();
        ClearPreview();
        _connectionString = null;

        if (SelectedConnection is not { } connection)
        {
            SetStatus(L["Schema.SelectConnection"]);
            UpdateButtons();
            return;
        }

        if (!string.Equals(connection.DriverId, _tableData.DriverId, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus(L["Schema.SqliteOnly"]);
            UpdateButtons();
            return;
        }

        // 文件不存在的连接不能碰：SQLite 打开不存在的路径会静默建一个空库，
        // 那正好把「清理失效连接」要处理的东西又造回来。
        if (connection.IsMissing)
        {
            SetStatus(L.Format("Schema.MissingFile", connection.SourcePath ?? connection.Name), error: true);
            UpdateButtons();
            return;
        }

        _busy = true;
        UpdateButtons();
        try
        {
            _connectionString = await _connections.ResolveConnectionStringAsync(connection).ConfigureAwait(true);
            var schemas = await _tableData.GetTablesAsync(_connectionString).ConfigureAwait(true);
            foreach (var schema in schemas)
            {
                _tables.Add(new DatabaseTableItem(schema));
            }

            TablesEmptyText.Text = L["Schema.NoTables"];
            TablesEmptyText.IsVisible = _tables.Count == 0;
            SetStatus(L.Format("Schema.TableCount", _tables.Count));

            // 行数单独查：GetTablesAsync 只回结构，拿不到 COUNT(*)。
            foreach (var item in _tables.ToArray())
            {
                try
                {
                    var page = await _tableData.LoadRowsAsync(_connectionString, item.Name, 0, 1)
                        .ConfigureAwait(true);
                    item.SetRowCount(page.TotalCount);
                }
                catch (Exception ex)
                {
                    // 单张表读不出来不该让整个清单失败（视图可能依赖别的对象）。
                    item.SetRowCount(0);
                    SetStatus(L.Format("Schema.TableRowsFailed", item.Name, ex.Message), error: true);
                }
            }

            if (_tables.Count > 0)
            {
                // 右键「表管理」直达那张表；找不到（表刚被删掉）就回落到第一张。
                TableList.SelectedItem = _initialTable is { } wanted
                    ? _tables.FirstOrDefault(item => string.Equals(item.Name, wanted, StringComparison.Ordinal))
                        ?? _tables[0]
                    : _tables[0];
            }
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Schema.Error", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private async Task LoadPreviewAsync(DatabaseTableItem table)
    {
        if (_tableData is null || _connectionString is null)
        {
            return;
        }

        try
        {
            var page = await _tableData.LoadRowsAsync(_connectionString, table.Name, 0, PreviewRows)
                .ConfigureAwait(true);
            BuildColumns(table.Schema);
            // 整体替换只发一次 Reset：逐条 Add 会让预览表在中间态重排 N 次。
            _preview.ReplaceAll(page.Rows.Select(row => new TableRowModel(row.Values, row.Key)).ToArray());

            PreviewEmptyText.Text = L["Grid.NoData"];
            PreviewEmptyText.IsVisible = _preview.Count == 0;
            SetStatus(L.Format("Schema.PreviewCount", table.Name, page.Rows.Count, page.TotalCount));
        }
        catch (Exception ex)
        {
            ClearPreview();
            SetStatus(L.Format("Schema.Error", ex.Message), error: true);
        }
    }

    /// <summary>预览列：只读，所以绑定用 OneWay，避免用户以为能在预览里改数据。</summary>
    private void BuildColumns(TableSchemaInfo schema)
    {
        PreviewGrid.Columns.Clear();
        for (var index = 0; index < schema.Columns.Count; index++)
        {
            PreviewGrid.Columns.Add(new DataGridTextColumn
            {
                Header = schema.Columns[index].Name,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 80,
                IsReadOnly = true,
                Binding = new Binding($"[{index}]")
                {
                    Mode = BindingMode.OneWay,
                    Converter = TableValueConverter.Instance,
                },
            });
        }
    }

    private void ClearPreview()
    {
        _preview.Clear();
        PreviewGrid.Columns.Clear();
        PreviewEmptyText.Text = L["Schema.PreviewHint"];
        PreviewEmptyText.IsVisible = true;
    }

    private void UpdateButtons()
    {
        var usable = _connectionString is not null && !_busy;
        var table = SelectedTable;
        NewTableButton.IsEnabled = usable;
        EditDataButton.IsEnabled = usable && table is not null;
        RenameTableButton.IsEnabled = usable && table is { IsEditable: true };
        DropTableButton.IsEnabled = usable && table is { IsEditable: true };
    }

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = ResolveBrush(error ? "ErrorBrush" : "MutedForegroundBrush");
    }

    private IBrush? ResolveBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : null;

    private async void OnConnectionChanged(object? sender, SelectionChangedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnTableChanged(object? sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
        if (SelectedTable is { } table)
        {
            await LoadPreviewAsync(table).ConfigureAwait(true);
        }
        else
        {
            ClearPreview();
        }
    }

    private async void OnNewTableClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null)
        {
            return;
        }

        var window = new CreateTableWindow(_tableData, _connectionString);
        if (await window.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
            if (window.CreatedTable is { } created)
            {
                SetStatus(L.Format("Schema.TableCreated", created));
            }
        }
    }

    private async void OnRenameTableClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var dialog = new InputDialog(
            L["Dialog.RenameTable.Title"],
            L["Dialog.RenameTable.Prompt"],
            table.Name);
        var name = await dialog.ShowDialog<string?>(this).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, table.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await _tableData.RenameTableAsync(_connectionString, table.Name, name.Trim()).ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(L.Format("Schema.TableRenamed", name.Trim()));
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnDropTableClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var confirm = new ConfirmDialog(
            L["App.Title"],
            L.Format("Schema.ConfirmDropTable", table.Name),
            L["Schema.DropTable"]);
        if (await confirm.ShowDialog<bool>(this).ConfigureAwait(true) != true)
        {
            return;
        }

        try
        {
            await _tableData.DropTableAsync(_connectionString, table.Name).ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(L.Format("Schema.TableDropped", table.Name));
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnEditDataClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var window = new TableDataWindow(_tableData, _connectionString, table.Name);
        await window.ShowDialog(this).ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private sealed class LocalizedText
    {
        public string this[string key] => Loc?[key] ?? key;

        public string Format(string key, params object[] args) => Loc?.Format(key, args) ?? key;
    }

    private static readonly LocalizedText L = new();
}
