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

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? (Brush)FindResource("ErrorBrush")
            : (Brush)FindResource("MutedForegroundBrush");
    }

    /// <summary>DataGrid 索引器路径里 <c>]</c> 是分隔符，需要按 WPF 规则转义。</summary>
    private static string EscapePath(string name) =>
        name.Replace("^", "^^", StringComparison.Ordinal).Replace("]", "^]", StringComparison.Ordinal);
}
