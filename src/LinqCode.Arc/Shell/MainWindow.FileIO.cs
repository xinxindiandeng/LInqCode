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
using LinqCode.Core.Queries;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    private async Task OpenViaDialogAsync()
    {
        var title = ArcLocalizationHub.Current?["Dialog.OpenQuery"] ?? "打开查询";
        var allFiles = ArcLocalizationHub.Current?["Dialog.Filter.AllFiles"] ?? "所有文件";
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType($"{title} (*.linq)") { Patterns = ["*.linq"] },
                new FilePickerFileType("C# (*.cs)") { Patterns = ["*.cs"] },
                new FilePickerFileType(allFiles) { Patterns = ["*"] },
            ],
        }).ConfigureAwait(true);

        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        OpenPath(path);
    }

    private void OpenPath(string path)
    {
        if (_shell is null)
        {
            return;
        }

        try
        {
            _shell.Documents.OpenFile(path);
            RefreshRecentMenu();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
    }

    private async Task<bool> SaveSelectedAsync(bool saveAs)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return false;
        }

        return await SaveDocumentAsync(document, saveAs).ConfigureAwait(true);
    }

    private async Task<bool> SaveDocumentAsync(ArcDocument document, bool saveAs)
    {
        if (_shell is null)
        {
            return false;
        }

        try
        {
            if (!saveAs && document.FilePath is { } existingPath)
            {
                _shell.Documents.SaveFileAs(document, existingPath);
                RefreshRecentMenu();
                return true;
            }

            var title = ArcLocalizationHub.Current?["Dialog.SaveQuery"] ?? "保存查询";
            var allFiles = ArcLocalizationHub.Current?["Dialog.Filter.AllFiles"] ?? "所有文件";
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = document.Title,
                DefaultExtension = "linq",
                FileTypeChoices =
                [
                    new FilePickerFileType($"{title} (*.linq)") { Patterns = ["*.linq"] },
                    new FilePickerFileType(allFiles) { Patterns = ["*"] },
                ],
            }).ConfigureAwait(true);

            if (file?.TryGetLocalPath() is not { } path)
            {
                return false;
            }

            _shell.Documents.SaveFileAs(document, path);
            RefreshRecentMenu();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    /// <summary>关闭脏文档时的确认；选择保存时复用同一条保存链路，失败就保持标签不关。</summary>
    private async Task<bool> ConfirmCloseAsync(ArcDocument document)
    {
        var localizer = ArcLocalizationHub.Current;
        var message = localizer?.Format("Dialog.UnsavedClose.SaveMessage", document.Title)
            ?? $"“{document.Title}”有未保存的更改。关闭前要保存吗？";
        var dialog = new UnsavedChangesDialog(message)
        {
            Title = localizer?["Dialog.UnsavedClose.Title"] ?? "未保存的更改",
        };

        if (!await dialog.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            return false;
        }

        return dialog.Choice switch
        {
            UnsavedChangesChoice.Save => await SaveDocumentAsync(document, saveAs: false).ConfigureAwait(true),
            UnsavedChangesChoice.Discard => true,
            _ => false,
        };
    }

    private void RefreshRecentMenu()
    {
        OpenRecentMenu.Items.Clear();
        var recent = _shell?.Documents.RecentFiles ?? [];
        if (recent.Count == 0)
        {
            OpenRecentMenu.Items.Add(new MenuItem
            {
                Header = ArcLocalizationHub.Current?["Menu.File.NoRecent"] ?? "（暂无最近文件）",
                IsEnabled = false,
            });
            return;
        }

        foreach (var path in recent)
        {
            var item = new MenuItem { Header = path };
            ToolTip.SetTip(item, path);
            item.Click += (_, _) => OpenPath(path);
            OpenRecentMenu.Items.Add(item);
        }
    }

    private void ShowError(string message)
    {
        var dialog = new Window
        {
            Title = "LinqCode",
            Width = 430,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (IBrush?)this.FindResource("WindowBackgroundBrush"),
            Foreground = (IBrush?)this.FindResource("ForegroundBrush"),
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(22, 18),
            },
        };
        dialog.ShowDialog(this);
    }

}
