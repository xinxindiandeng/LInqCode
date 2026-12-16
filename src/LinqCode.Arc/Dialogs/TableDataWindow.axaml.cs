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
        RowsGrid.SizeChanged += (_, _) => ApplyColumnWidths();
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