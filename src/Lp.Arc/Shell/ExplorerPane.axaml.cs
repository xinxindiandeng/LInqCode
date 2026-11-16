using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Lp.Abstractions.Schema;
using Lp.Arc.Localization;
using Lp.Arc.Services.Connections;
using Lp.Arc.Services.Explorer;

namespace Lp.Arc.Shell;

/// <summary>
/// 资源管理器的交互：页签切换、打开脚本目录、双击打开脚本/示例。
/// </summary>
/// <remarks>
/// 这些动作都是「界面知道怎么把服务层的调用串起来」的事，所以放在视图层而非服务层；
/// 服务层只提供 <c>ReadScript</c> / <c>EnsureScriptsRoot</c> 这种单一职责的入口。
/// </remarks>
public partial class ExplorerPane : UserControl
{
    public ExplorerPane()
    {
        InitializeComponent();
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;

    private void OnMyScriptsClick(object? sender, RoutedEventArgs e)
    {
        if (Shell is { } shell)
        {
            shell.IsSamples = false;
        }
    }

    private void OnSamplesClick(object? sender, RoutedEventArgs e)
    {
        if (Shell is { } shell)
        {
            shell.IsSamples = true;
        }
    }

    /// <summary>打开脚本目录。用系统默认文件管理器，不自己实现浏览窗口。</summary>
    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Shell?.Explorer is not { } explorer)
        {
            return;
        }

        try
        {
            var root = explorer.EnsureScriptsRoot();
            // UseShellExecute 在三个系统上都会交给桌面外壳（资源管理器 / Finder / xdg-open）。
            using var process = Process.Start(new ProcessStartInfo(root) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 没有桌面外壳（服务器/无头环境）时不应崩：只是打不开文件夹而已。
            explorer.Reload();
        }
    }

    private void OnScriptDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Shell is not { } shell || sender is not ListBox list || list.SelectedItem is not ExploredScript script)
        {
            return;
        }

        shell.OpenScript(script);
    }

    private void OnSampleDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Shell is not { } shell || sender is not TreeView tree || tree.SelectedItem is not ArcSampleNode node)
        {
            return;
        }

        shell.OpenSample(node);
    }

    private void OnRefreshSchemaClick(object? sender, RoutedEventArgs e) => Shell?.RefreshSchema();

    private Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;

    private static string L(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    private void OnManageClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control anchor)
        {
            ShowSchemaMenu(anchor, SchemaTree.SelectedItem as ArcSchemaNode);
        }
    }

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
        menu.Items.Add(new Separator());

        var newTable = CreateMenuItem(L("Schema.NewTable", "New table…"),
            () => _ = shell.Database.CreateTableAsync(owner, node));
        newTable.IsEnabled = hasConnection;
        menu.Items.Add(newTable);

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

        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem(L("Schema.Refresh", "Refresh"),
            () => shell.RefreshSchema()));
        menu.ShowAt(anchor);
    }

    private static MenuItem CreateMenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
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
