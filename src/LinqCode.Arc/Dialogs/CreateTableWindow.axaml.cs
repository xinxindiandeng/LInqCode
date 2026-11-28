using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>新建表：列定义先收集成草稿，最后一次性交给驱动执行 CREATE TABLE。</summary>
public partial class CreateTableWindow : Window
{
    private readonly ITableDataService _service = null!;
    private readonly string _connectionString = string.Empty;
    private readonly ObservableCollection<TableColumnDraft> _columns = [];

    public CreateTableWindow()
    {
        InitializeComponent();
        ColumnsGrid.ItemsSource = _columns;
        AddDefaultColumns();
    }

    public CreateTableWindow(ITableDataService service, string connectionString)
        : this()
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _connectionString = connectionString;
    }

    /// <summary>创建成功的表名；取消时为空。</summary>
    public string? CreatedTable { get; private set; }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private void AddDefaultColumns()
    {
        _columns.Add(new TableColumnDraft
        {
            Name = "Id",
            DataType = "INTEGER",
            IsPrimaryKey = true,
            IsAutoIncrement = true,
            IsNullable = false,
        });
        _columns.Add(new TableColumnDraft { Name = "Name", DataType = "TEXT" });
    }

    private void OnAddColumnClick(object? sender, RoutedEventArgs e) =>
        _columns.Add(new TableColumnDraft());

    private void OnRemoveColumnClick(object? sender, RoutedEventArgs e)
    {
        if (ColumnsGrid.SelectedItem is TableColumnDraft column)
        {
            _columns.Remove(column);
        }
    }

    private async void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        HideError();
        var name = NameBox.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            ShowError(Loc?["Dialog.CreateTable.NameRequired"] ?? "Enter a table name.");
            return;
        }

        if (_columns.Count == 0)
        {
            ShowError(Loc?["Dialog.CreateTable.ColumnNameRequired"] ?? "Every column needs a name.");
            return;
        }

        var columns = new List<TableColumnInfo>(_columns.Count);
        foreach (var draft in _columns)
        {
            var columnName = draft.Name.Trim();
            if (columnName.Length == 0)
            {
                ShowError(Loc?["Dialog.CreateTable.ColumnNameRequired"] ?? "Every column needs a name.");
                return;
            }

            columns.Add(new TableColumnInfo(
                columnName,
                draft.DataType,
                draft.IsNullable,
                draft.IsPrimaryKey,
                draft.IsAutoIncrement));
        }

        try
        {
            await _service.CreateTableAsync(_connectionString, new TableSchemaInfo(name, columns))
                .ConfigureAwait(true);
            CreatedTable = name;
            Close(true);
        }
        catch (Exception ex)
        {
            ShowError(Loc?.Format("Dialog.CreateTable.CreateFailed", ex.Message) ?? ex.Message);
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }

    private void HideError() => ErrorText.IsVisible = false;
}