using System.Collections.ObjectModel;
using System.Windows;
using LinqCode.Abstractions.Database;
using LinqCode.Localization;

namespace LinqCode.UI.Dialogs;

public partial class CreateTableDialog : Window
{
    private static readonly string[] ColumnTypes = ["INTEGER", "TEXT", "REAL", "BLOB"];

    private readonly ITableDataService _service;
    private readonly string _connectionString;
    private readonly ILocalizer _localizer;

    public CreateTableDialog(ITableDataService service, string connectionString, ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(localizer);
        _service = service;
        _connectionString = connectionString;
        _localizer = localizer;

        InitializeComponent();
        DataContext = this;
        TypeColumn.ItemsSource = ColumnTypes;
        Columns.Add(new TableColumnDraft("Id", "INTEGER")
        {
            IsNullable = false,
            IsPrimaryKey = true,
            IsAutoIncrement = true,
        });
        Columns.Add(new TableColumnDraft("Name", "TEXT"));
        Loaded += (_, _) => NameBox.Focus();
    }

    public ObservableCollection<TableColumnDraft> Columns { get; } = [];

    /// <summary>创建成功后的表名；失败时为空。</summary>
    public string CreatedTable { get; private set; } = string.Empty;

    private void OnAddColumnClick(object sender, RoutedEventArgs e) =>
        Columns.Add(new TableColumnDraft("Column" + (Columns.Count + 1)));

    private void OnRemoveColumnClick(object sender, RoutedEventArgs e)
    {
        if (ColumnsGrid.SelectedItem is TableColumnDraft draft && Columns.Count > 1)
        {
            Columns.Remove(draft);
        }
    }

    private async void OnCreateClick(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError(_localizer["Dialog.CreateTable.NameRequired"]);
            return;
        }

        if (Columns.Any(column => string.IsNullOrWhiteSpace(column.Name)))
        {
            ShowError(_localizer["Dialog.CreateTable.ColumnNameRequired"]);
            return;
        }

        CreateButton.IsEnabled = false;
        try
        {
            var schema = new TableSchemaInfo(
                name,
                Columns.Select(column => new TableColumnInfo(
                    column.Name.Trim(),
                    column.DataType,
                    column.IsNullable,
                    column.IsPrimaryKey,
                    column.IsAutoIncrement)).ToArray());

            await _service.CreateTableAsync(_connectionString, schema).ConfigureAwait(true);
            CreatedTable = name;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError(_localizer.Format("Dialog.CreateTable.CreateFailed", ex.Message));
        }
        finally
        {
            CreateButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}