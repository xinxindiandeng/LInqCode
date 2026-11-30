using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Explorer;

namespace LinqCode.Arc.Shell;

public partial class ExplorerPane : UserControl
{
    // 结构树：右键菜单、选中同步、双击与按下三路入口。
    /// <summary>连接区的管理菜单：与 WPF 的「整理」以及树右键共用一份，避免两处各写一套。</summary>
    private void ShowSchemaMenu(Control anchor, ArcSchemaNode? node)
    {
        if (Shell is not { } shell || OwnerWindow is not { } owner)
        {
            return;
        }

        var hasConnection = node?.Connection is not null ||
            shell.Documents.SelectedDocument?.Connection is not null ||
            shell.Connections?.Connections.Count > 0;
        var menu = new MenuFlyout();
        menu.Items.Add(CreateMenuItem(L("Schema.NewDatabase", "New database…"),
            () => _ = shell.Database.CreateDatabaseAsync(owner)));
        menu.Items.Add(CreateMenuItem(L("Schema.OpenDatabase", "Open database…"),
            () => _ = shell.Database.OpenDatabaseAsync(owner)));
        menu.Items.Add(CreateMenuItem(L("Schema.ManagerTitle", "Database manager"),
            () => _ = shell.Database.OpenManagerAsync(owner, node)));
        menu.Items.Add(new Separator());

        var newTable = CreateMenuItem(L("Schema.NewTable", "New table…"),
            () => _ = shell.Database.CreateTableAsync(owner, node));
        newTable.IsEnabled = hasConnection;
        menu.Items.Add(newTable);

        // 「数据库管理」看整库，「表管理」直达右键的那张表；后者只在表/视图上出现。
        if (node?.Kind is SchemaNodeKind.Table or SchemaNodeKind.View)
        {
            menu.Items.Add(CreateMenuItem(L("Schema.TableManager", "Table manager"),
                () => _ = shell.Database.OpenManagerAsync(owner, node, node.Name)));
        }

        if (node?.Kind is SchemaNodeKind.Table or SchemaNodeKind.View)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem(L("Schema.EditData", "View/Edit data…"),
                () => _ = shell.Database.EditDataAsync(owner, node)));
        }

        if (node?.Kind == SchemaNodeKind.Table)
        {
            menu.Items.Add(CreateMenuItem(L("Schema.RenameTable", "Rename table…"),
                () => _ = shell.Database.RenameTableAsync(owner, node)));
            menu.Items.Add(CreateMenuItem(L("Schema.DropTable", "Delete table…"),
                () => _ = shell.Database.DropTableAsync(owner, node)));
        }

        // 连接根节点才有的一组：重命名 / 复位名称 / 复制数据库名。
        if (node?.Kind == SchemaNodeKind.Connection && node.Connection is { } connection)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem(L("Schema.RenameConnection", "Rename connection…"),
                () => _ = RenameConnectionAsync(connection)));
            menu.Items.Add(CreateMenuItem(L("Schema.ResetConnectionName", "Reset connection name"),
                () => _ = ResetConnectionNameAsync(connection)));
            menu.Items.Add(CreateMenuItem(L("Schema.CopyDatabaseName", "Copy database name"),
                () => _ = CopyDatabaseNameAsync(connection)));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem(L("Schema.Refresh", "Refresh"),
            () => shell.RefreshSchema()));
        menu.ShowAt(anchor);
    }

    private void OnSchemaSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SchemaTree.SelectedItem is not ArcSchemaNode node ||
            Shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        if (!ReferenceEquals(document.Connection, node.Connection))
        {
            document.Connection = node.Connection;
        }
    }

    private void OnSchemaTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Shell is not { } shell || SchemaTree.SelectedItem is not ArcSchemaNode node)
        {
            return;
        }

        if (node.Kind is SchemaNodeKind.Connection or SchemaNodeKind.Folder)
        {
            node.IsExpanded = !node.IsExpanded;
            return;
        }

        if (node.Kind is SchemaNodeKind.Table or SchemaNodeKind.View && OwnerWindow is { } owner)
        {
            _ = shell.Database.EditDataAsync(owner, node);
        }
    }

    private void OnSchemaTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(SchemaTree).Properties.IsRightButtonPressed)
        {
            return;
        }

        if (e.Source is Visual visual &&
            visual.FindAncestorOfType<TreeViewItem>() is { DataContext: ArcSchemaNode node } container)
        {
            container.IsSelected = true;
            ShowSchemaMenu(container, node);
            e.Handled = true;
        }
    }
}
