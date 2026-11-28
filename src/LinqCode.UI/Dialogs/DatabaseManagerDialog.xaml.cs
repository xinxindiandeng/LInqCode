using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Localization;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// 数据库管理：左边是这个库里的表，右边是选中表的前若干行预览，底部是建表/改名/删表/改数据。
/// 与 Avalonia 版 <c>DatabaseManagerWindow</c> 同一布局同一行为；数据操作全部经
/// <see cref="ITableDataService"/>，界面不拼 SQL。
/// </summary>
public partial class DatabaseManagerDialog : Window
{
    private const int PreviewRows = 100;

    private readonly ITableDataService _service;
    private readonly ILocalizer _localizer;
    private readonly IReadOnlyList<ConnectionInfo> _connections;
    private readonly Func<ConnectionInfo, CancellationToken, Task<string?>> _resolveConnectionString;
    private readonly string? _initialTable;
    private readonly ObservableCollection<TableEntry> _tables = [];

    private string? _connectionString;
    private bool _busy;

    public DatabaseManagerDialog(
        ITableDataService service,
        ILocalizer localizer,
        IReadOnlyList<ConnectionInfo> connections,
        ConnectionInfo? initial,
        string? initialTable,
        Func<ConnectionInfo, CancellationToken, Task<string?>> resolveConnectionString)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(resolveConnectionString);
        _service = service;
        _localizer = localizer;
        _connections = connections;
        _initialTable = initialTable;
        _resolveConnectionString = resolveConnectionString;

        InitializeComponent();
        TableList.ItemsSource = _tables;
        ConnectionBox.ItemsSource = _connections;
        ConnectionBox.SelectedItem = initial ?? (_connections.Count > 0 ? _connections[0] : null);
        Loaded += async (_, _) => await ReloadAsync().ConfigureAwait(true);
    }

    private ConnectionInfo? SelectedConnection => ConnectionBox.SelectedItem as ConnectionInfo;

    private TableEntry? SelectedTable => TableList.SelectedItem as TableEntry;

    /// <summary>换库或刷新：读表清单，再逐表补行数。</summary>
    private async Task ReloadAsync()
    {
        if (_busy)
        {
            return;
        }

        _tables.Clear();
        ClearPreview();
        _connectionString = null;

        if (SelectedConnection is not { } connection)
        {
            SetStatus(_localizer["Schema.NoConnection"]);
            UpdateButtons();
            return;
        }

        if (!string.Equals(connection.DriverId, _service.DriverId, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus(_localizer["Schema.SqliteOnly"]);
            UpdateButtons();
            return;
        }

        // 文件不存在的连接不能碰：SQLite 打开不存在的路径会静默建一个空库。
        if (ConnectionSource.IsMissing(connection))
        {
            SetStatus(_localizer.Format("Schema.MissingFile", connection.Name), error: true);
            UpdateButtons();
            return;
        }

        _busy = true;
        UpdateButtons();
        try
        {
            var connectionString = await _resolveConnectionString(connection, CancellationToken.None)
                .ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                SetStatus(_localizer["Schema.ConnectionRequired"], error: true);
                return;
            }

            _connectionString = connectionString;
            var schemas = await _service.GetTablesAsync(connectionString, CancellationToken.None)
                .ConfigureAwait(true);
            foreach (var schema in schemas)
            {
                _tables.Add(new TableEntry(schema, _localizer));
            }

            TablesEmptyText.Text = _localizer["Schema.NoTables"];
            TablesEmptyText.Visibility = _tables.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SetStatus(_localizer.Format("Schema.TableCount", _tables.Count));

            // 行数单独查：GetTablesAsync 只回结构，拿不到 COUNT(*)。
            foreach (var item in _tables.ToArray())
            {
                try
                {
                    var page = await _service.LoadRowsAsync(
                        connectionString,
                        item.Name,
                        0,
                        1,
                        CancellationToken.None).ConfigureAwait(true);
                    item.SetRowCount(page.TotalCount);
                }
                catch (Exception ex)
                {
                    // 单张表读不出来不该让整个清单失败（视图可能依赖别的对象）。
                    item.SetRowCount(0);
                    SetStatus(_localizer.Format("Schema.TableRowsFailed", item.Name, ex.Message), error: true);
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
            SetStatus(_localizer.Format("Schema.Error", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private async Task LoadPreviewAsync(TableEntry table)
    {
        if (_connectionString is null)
        {
            return;
        }

        try
        {
            var page = await _service.LoadRowsAsync(_connectionString, table.Name, 0, PreviewRows, CancellationToken.None)
                .ConfigureAwait(true);
            BuildPreview(table.Schema);
            SetStatus(_localizer.Format("Schema.PreviewCount", table.Name, page.Rows.Count, page.TotalCount));
        }
        catch (Exception ex)
        {
            ClearPreview();
            SetStatus(_localizer.Format("Schema.Error", ex.Message), error: true);
        }
    }

    /// <summary>预览只读：DataTable 直接喂给 DataView，不引入可编辑状态。</summary>
    private void BuildPreview(TableSchemaInfo schema)
    {
        var table = new DataTable(schema.Name) { Locale = CultureInfo.InvariantCulture };
        foreach (var column in schema.Columns)
        {
            table.Columns.Add(column.Name, typeof(object));
        }

        PreviewGrid.Columns.Clear();
        foreach (var column in schema.Columns)
        {
            PreviewGrid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Name,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 80,
                IsReadOnly = true,
                Binding = new Binding($"[{EscapePath(column.Name)}]")
                {
                    Mode = BindingMode.OneWay,
                    Converter = TableValueConverter.Instance,
                },
            });
        }

        PreviewGrid.ItemsSource = table.DefaultView;
        PreviewEmptyText.Visibility = Visibility.Collapsed;
    }

    private void ClearPreview()
    {
        PreviewGrid.ItemsSource = null;
        PreviewGrid.Columns.Clear();
        PreviewEmptyText.Text = _localizer["Schema.PreviewHint"];
        PreviewEmptyText.Visibility = Visibility.Visible;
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
        StatusText.Foreground = error
            ? (Brush)FindResource("ErrorBrush")
            : (Brush)FindResource("MutedForegroundBrush");
    }

    private async void OnConnectionChanged(object sender, SelectionChangedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnRefreshClick(object sender, RoutedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnTableChanged(object sender, SelectionChangedEventArgs e)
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

    private async void OnNewTableClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null)
        {
            return;
        }

        var dialog = new CreateTableDialog(_service, _connectionString, _localizer)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() == true)
        {
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(_localizer.Format("Schema.TableCreated", dialog.CreatedTable));
        }
    }

    private async void OnRenameTableClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var dialog = new RenameDialog(
            table.Name,
            _localizer["Dialog.RenameTable.Title"],
            _localizer["Dialog.RenameTable.Prompt"])
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true ||
            string.Equals(dialog.NewName, table.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await _service.RenameTableAsync(_connectionString, table.Name, dialog.NewName, CancellationToken.None)
                .ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(_localizer.Format("Schema.TableRenamed", dialog.NewName));
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnDropTableClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        if (MessageBox.Show(
                _localizer.Format("Schema.ConfirmDropTable", table.Name),
                _localizer["App.Title"],
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            await _service.DropTableAsync(_connectionString, table.Name, CancellationToken.None)
                .ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(_localizer.Format("Schema.TableDropped", table.Name));
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnEditDataClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var dialog = new TableDataDialog(_service, _connectionString, table.Name, _localizer)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        await ReloadAsync().ConfigureAwait(true);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>DataGrid 索引器路径里 <c>]</c> 是分隔符，需要按 WPF 规则转义。</summary>
    private static string EscapePath(string name) =>
        name.Replace("^", "^^", StringComparison.Ordinal).Replace("]", "^]", StringComparison.Ordinal);

    /// <summary>左侧表项：表名 + 「N 列 · N 行」摘要；行数查完前先占位。</summary>
    private sealed class TableEntry : INotifyPropertyChanged
    {
        private readonly ILocalizer _localizer;
        private string _detail;

        public TableEntry(TableSchemaInfo schema, ILocalizer localizer)
        {
            Schema = schema;
            _localizer = localizer;
            _detail = localizer.Format("Schema.TableSummary", schema.Columns.Count, "…");
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public TableSchemaInfo Schema { get; }

        public string Name => Schema.Name;

        public bool IsEditable => Schema.IsEditable;

        public string Detail
        {
            get => _detail;
            private set
            {
                _detail = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail)));
            }
        }

        /// <summary>回填行数；只影响摘要，不动表结构。</summary>
        public void SetRowCount(int total) =>
            Detail = _localizer.Format("Schema.TableSummary", Schema.Columns.Count, total);
    }
}
