using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    private async void OnOpenClick(object? sender, RoutedEventArgs e) =>
        await OpenViaDialogAsync().ConfigureAwait(true);

    private async void OnSaveClick(object? sender, RoutedEventArgs e) =>
        await SaveSelectedAsync(saveAs: false).ConfigureAwait(true);

    private async void OnSaveAsClick(object? sender, RoutedEventArgs e) =>
        await SaveSelectedAsync(saveAs: true).ConfigureAwait(true);

    private async void OnSaveAllClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is null)
        {
            return;
        }

        foreach (var document in _shell.Documents.Documents.Where(candidate => candidate.IsDirty).ToArray())
        {
            if (!await SaveDocumentAsync(document, saveAs: false).ConfigureAwait(true))
            {
                break;
            }
        }
    }

    private async void OnCloseAllClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is not null)
        {
            await _shell.Documents.CloseAllAsync().ConfigureAwait(true);
        }
    }

    private async void OnCloseUnmodifiedClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is not null)
        {
            await _shell.Documents.CloseUnmodifiedAsync().ConfigureAwait(true);
        }
    }

    private async void OnRevertClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { FilePath: { } path } document)
        {
            return;
        }

        if (document.IsDirty)
        {
            var message = ArcLocalizationHub.Current?.Format("Dialog.Revert.Message", Path.GetFileName(path))
                ?? $"“{Path.GetFileName(path)}”有未保存的更改，重新加载会丢弃它们。继续吗？";
            var confirmed = await new ConfirmDialog(
                ArcLocalizationHub.Current?["Dialog.Revert.Title"] ?? "重新加载",
                message,
                ArcLocalizationHub.Current?["Dialog.Revert.Title"] ?? "重新加载")
                .ShowDialog<bool>(this)
                .ConfigureAwait(true);
            if (!confirmed)
            {
                return;
            }
        }

        try
        {
            _shell.Documents.RevertFile(document);
            RefreshRecentMenu();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
    }

    private async void OnRenameClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { FilePath: { } path } document)
        {
            return;
        }

        var dialog = new InputDialog(
            ArcLocalizationHub.Current?["Menu.File.Rename"] ?? "重命名",
            ArcLocalizationHub.Current?["Dialog.Rename.Prompt"] ?? "新的文件名",
            Path.GetFileName(path));
        var name = await dialog.ShowDialog<string?>(this).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            _shell.Documents.RenameFile(document, name);
            document.ReportStatus(ArcLocalizationHub.Current?.Format("Status.Renamed", Path.GetFileName(document.FilePath))
                ?? $"已重命名为 {Path.GetFileName(document.FilePath)}");
            RefreshRecentMenu();
            _shell.Explorer.Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowError(ex.Message);
        }
    }

    private void OnOpenContainingFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument?.FilePath is not { } path)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                using var process = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError(ex.Message);
        }
    }

}
