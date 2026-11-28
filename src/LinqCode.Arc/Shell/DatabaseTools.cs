using Avalonia.Controls;
using Avalonia.Platform.Storage;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Schema;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

/// <summary>
/// 数据库工具的界面编排：建库/打开库、建表/改名/删表、表数据编辑。
/// </summary>
/// <remarks>
/// 文件选择与对话框都在这一层，服务层只经 <see cref="ITableDataService"/>、
/// <see cref="ArcConnectionService"/> 提供动作，离屏验收可以完全没有窗口。
/// </remarks>
public sealed class DatabaseTools
{
    private readonly ShellViewModel _shell;

    public DatabaseTools(ShellViewModel shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private ITableDataService? TableData => _shell.TableData;

    public bool CanUseTableData => TableData is not null;

    public async Task CreateDatabaseAsync(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (_shell.Connections is not { } connections)
        {
            return;
        }

        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc?["Schema.NewDatabase"],
            SuggestedFileName = "database.db",
            DefaultExtension = "db",
            ShowOverwritePrompt = true,
            FileTypeChoices =
            [
                new FilePickerFileType("SQLite") { Patterns = ["*.db", "*.sqlite"] },
            ],
        }).ConfigureAwait(true);

        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            await connections.CreateDatabaseAsync(path).ConfigureAwait(true);
            _shell.RefreshSchema();
            Report(Loc?.Format("Schema.DatabaseCreated", path) ?? path);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(owner, Loc?.Format("Schema.DatabaseCreateFailed", ex.Message) ?? ex.Message)
                .ConfigureAwait(true);
        }
    }

    public async Task OpenDatabaseAsync(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (_shell.Connections is not { } connections)
        {
            return;
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc?["Schema.OpenDatabase"],
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("SQLite") { Patterns = ["*.db", "*.sqlite", "*.db3"] },
            ],
        }).ConfigureAwait(true);

        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            await connections.OpenDatabaseAsync(path).ConfigureAwait(true);
            _shell.RefreshSchema();
            Report(Loc?.Format("Schema.DatabaseOpened", path) ?? path);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(owner, Loc?.Format("Schema.DatabaseOpenFailed", ex.Message) ?? ex.Message)
                .ConfigureAwait(true);
        }
    }

    /// <summary>双击表/视图或右键「查看/编辑数据」。</summary>
    public async Task EditDataAsync(Window owner, ArcSchemaNode? node)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var context = await ResolveTableAsync(owner, node, allowView: true).ConfigureAwait(true);
        if (context is null)
        {
            return;
        }

        var window = new TableDataWindow(context.Value.Service, context.Value.ConnectionString, context.Value.TableName);
        await window.ShowDialog(owner).ConfigureAwait(true);
        _shell.RefreshSchema();
    }

    /// <summary>
    /// 打开数据库管理窗口：一个库里的表清单 + 数据预览 + 建表/改名/删表，都在一处。
    /// </summary>
    /// <remarks>
    /// 与右键菜单并存而不是替代：右键是「就地处理这一张表」，管理窗口是「这一库里有哪些表」。
    /// 树节点上的表右键入口留着，因为用户已经在那里了，多开一个窗口反而是绕。
    /// </remarks>
    public async Task OpenManagerAsync(Window owner, ArcSchemaNode? node = null, string? initialTable = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (_shell.Connections is not { } connections || TableData is not { } service)
        {
            await MessageDialog.ShowAsync(owner, Loc?["Schema.TableOperationFailed"] ?? "Table tools are unavailable.")
                .ConfigureAwait(true);
            return;
        }

        var initial = node?.Connection
            ?? _shell.Documents.SelectedDocument?.Connection
            ?? connections.Connections.FirstOrDefault();

        var window = new DatabaseManagerWindow(connections, service, initial, initialTable);
        await window.ShowDialog(owner).ConfigureAwait(true);
        _shell.RefreshSchema();
    }

    public async Task CreateTableAsync(Window owner, ArcSchemaNode? node = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var connection = ResolveConnection(node);
        if (connection is null)
        {
            await MessageDialog.ShowAsync(owner, Loc?["Schema.ConnectionRequired"] ?? "Select a connection first.")
                .ConfigureAwait(true);
            return;
        }

        var context = await ResolveConnectionAsync(owner, connection).ConfigureAwait(true);
        if (context is null)
        {
            return;
        }

        var window = new CreateTableWindow(context.Value.Service, context.Value.ConnectionString);
        if (await window.ShowDialog<bool>(owner).ConfigureAwait(true) && window.CreatedTable is { } created)
        {
            _shell.RefreshSchema();
            Report(Loc?.Format("Schema.TableCreated", created) ?? created);
        }
    }

    public async Task RenameTableAsync(Window owner, ArcSchemaNode? node)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var context = await ResolveTableAsync(owner, node, allowView: false).ConfigureAwait(true);
        if (context is null)
        {
            return;
        }

        var dialog = new InputDialog(
            Loc?["Dialog.RenameTable.Title"] ?? "Rename table",
            Loc?["Dialog.RenameTable.Prompt"] ?? "Enter a new table name:",
            context.Value.TableName);
        var name = await dialog.ShowDialog<string?>(owner).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name) ||
            string.Equals(name, context.Value.TableName, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await context.Value.Service.RenameTableAsync(context.Value.ConnectionString, context.Value.TableName, name.Trim())
                .ConfigureAwait(true);
            _shell.RefreshSchema();
            Report(Loc?.Format("Schema.TableRenamed", name.Trim()) ?? name.Trim());
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(owner, Loc?.Format("Schema.TableOperationFailed", ex.Message) ?? ex.Message)
                .ConfigureAwait(true);
        }
    }

    public async Task DropTableAsync(Window owner, ArcSchemaNode? node)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var context = await ResolveTableAsync(owner, node, allowView: false).ConfigureAwait(true);
        if (context is null)
        {
            return;
        }

        var confirm = new ConfirmDialog(
            Loc?["App.Title"] ?? "LinqCode",
            Loc?.Format("Schema.ConfirmDropTable", context.Value.TableName) ?? context.Value.TableName,
            Loc?["Schema.DropTable"] ?? "Delete table");
        if (!await confirm.ShowDialog<bool>(owner).ConfigureAwait(true))
        {
            return;
        }

        try
        {
            await context.Value.Service.DropTableAsync(context.Value.ConnectionString, context.Value.TableName).ConfigureAwait(true);
            _shell.RefreshSchema();
            Report(Loc?.Format("Schema.TableDropped", context.Value.TableName) ?? context.Value.TableName);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(owner, Loc?.Format("Schema.TableOperationFailed", ex.Message) ?? ex.Message)
                .ConfigureAwait(true);
        }
    }

    private ArcConnection? ResolveConnection(ArcSchemaNode? node) =>
        node?.Connection
        ?? _shell.Documents.SelectedDocument?.Connection
        ?? _shell.Connections?.Connections.FirstOrDefault();

    private async Task<(ITableDataService Service, string ConnectionString)?> ResolveConnectionAsync(
        Window owner,
        ArcConnection connection)
    {
        if (TableData is not { } service || _shell.Connections is not { } connections)
        {
            await MessageDialog.ShowAsync(owner, Loc?["Schema.TableOperationFailed"] ?? "Table tools are unavailable.")
                .ConfigureAwait(true);
            return null;
        }

        if (!string.Equals(connection.DriverId, service.DriverId, StringComparison.OrdinalIgnoreCase))
        {
            await MessageDialog.ShowAsync(owner, Loc?["Schema.SqliteOnly"] ?? "SQLite only.")
                .ConfigureAwait(true);
            return null;
        }

        try
        {
            var connectionString = await connections.ResolveConnectionStringAsync(connection).ConfigureAwait(true);
            return (service, connectionString);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(owner, Loc?.Format("Schema.TableOperationFailed", ex.Message) ?? ex.Message)
                .ConfigureAwait(true);
            return null;
        }
    }

    private async Task<(ITableDataService Service, string ConnectionString, string TableName)?> ResolveTableAsync(
        Window owner,
        ArcSchemaNode? node,
        bool allowView)
    {
        if (node is null || node.Kind is not (SchemaNodeKind.Table or SchemaNodeKind.View) ||
            (!allowView && node.Kind != SchemaNodeKind.Table))
        {
            await MessageDialog.ShowAsync(owner, Loc?["Schema.SelectTable"] ?? "Select a table or view first.")
                .ConfigureAwait(true);
            return null;
        }

        var context = await ResolveConnectionAsync(owner, node.Connection).ConfigureAwait(true);
        return context is { } resolved
            ? (resolved.Service, resolved.ConnectionString, node.Name)
            : null;
    }

    private void Report(string status) =>
        (_shell.Documents.SelectedDocument ?? _shell.Documents.ActiveDocument)?.ReportStatus(status);
}