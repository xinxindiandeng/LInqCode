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
    // 连接操作：改名、还原名、复制库名、状态上报与菜单项工厂。
    private async Task RenameConnectionAsync(ArcConnection connection)
    {
        if (OwnerWindow is not { } owner || Shell?.Connections is not { } connections)
        {
            return;
        }

        var dialog = new InputDialog(
            L("Schema.RenameConnection", "Rename connection"),
            L("Schema.RenamePrompt", "Enter a new connection name:"),
            connection.Name);
        var name = await dialog.ShowDialog<string?>(owner).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name) ||
            string.Equals(name.Trim(), connection.Name, StringComparison.Ordinal))
        {
            return;
        }

        await connections.RenameAsync(connection, name).ConfigureAwait(true);
        Shell.RefreshSchema();
        Report(ArcLocalizationHub.Current?.Format("Schema.ConnectionRenamed", name.Trim()) ?? name.Trim());
    }

    private async Task ResetConnectionNameAsync(ArcConnection connection)
    {
        if (OwnerWindow is not { } owner || Shell?.Connections is not { } connections)
        {
            return;
        }

        if (ConnectionNaming.Suggest(connection.Info) is not { } suggested)
        {
            await MessageDialog.ShowAsync(owner, L("Schema.NameNotDerivable", "No database name in the connection string."))
                .ConfigureAwait(true);
            return;
        }

        await connections.RenameAsync(connection, suggested).ConfigureAwait(true);
        Shell.RefreshSchema();
        Report(ArcLocalizationHub.Current?.Format("Schema.ConnectionRenamed", suggested) ?? suggested);
    }

    /// <summary>复制数据库名。剪贴板走项目既有封装（Avalonia 12 没有 <c>IClipboard.SetTextAsync</c>）。</summary>
    private Task CopyDatabaseNameAsync(ArcConnection connection)
    {
        var name = ConnectionNaming.Suggest(connection.Info) ?? connection.Name;
        new Platform.AvaloniaClipboardBackend().SetText(name);
        Report(ArcLocalizationHub.Current?.Format("Schema.DatabaseNameCopied", name) ?? name);
        return Task.CompletedTask;
    }

    private void Report(string status) =>
        (Shell?.Documents.SelectedDocument ?? Shell?.Documents.ActiveDocument)?.ReportStatus(status);

    private static MenuItem CreateMenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}
