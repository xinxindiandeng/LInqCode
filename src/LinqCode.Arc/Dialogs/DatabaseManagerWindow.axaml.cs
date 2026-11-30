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

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = ResolveBrush(error ? "ErrorBrush" : "MutedForegroundBrush");
    }

    private IBrush? ResolveBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : null;

    private static readonly LocalizedText L = new();
}
