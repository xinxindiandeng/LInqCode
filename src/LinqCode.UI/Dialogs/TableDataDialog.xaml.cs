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
    private string _keyColumn = KeyColumn;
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

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? (Brush)FindResource("ErrorBrush")
            : (Brush)FindResource("MutedForegroundBrush");
    }

    private bool IsDirty() => _table?.GetChanges() is not null;

    private bool ConfirmDiscard() =>
        !IsDirty() ||
        MessageBox.Show(
            _localizer["Dialog.TableData.DiscardPrompt"],
            _localizer["App.Title"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>隐藏行标识列不能和真实列重名：重名时 DataTable 会直接拒绝建表。</summary>
    internal static string ResolveKeyColumn(IEnumerable<string> columnNames)
    {
        var existing = columnNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = KeyColumn;
        for (var suffix = 1; existing.Contains(name); suffix++)
        {
            name = $"{KeyColumn}{suffix}";
        }

        return name;
    }

    /// <summary>DataGrid 索引器路径里 <c>]</c> 是分隔符，需要按 WPF 规则转义。</summary>
    private static string EscapePath(string name) =>
        name.Replace("^", "^^", StringComparison.Ordinal).Replace("]", "^]", StringComparison.Ordinal);
}