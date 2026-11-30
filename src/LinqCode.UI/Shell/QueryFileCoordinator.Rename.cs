using System.Diagnostics;
using System.IO;
using System.Windows;
using LinqCode.Abstractions.Execution;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Shell;

internal sealed partial class QueryFileCoordinator
{
    // 还原与改名：改名要先问新路径再落盘，然后把页签指向新文件。
    /// <summary>丢弃未保存修改，重新从磁盘读取当前标签页。</summary>
    public void Revert()
    {
        var tab = _host.SelectedTab;
        if (tab?.FilePath is not { } path || !File.Exists(path))
        {
            return;
        }

        if (tab.IsDirty &&
            MessageBox.Show(
                _services.Localizer.Format("Dialog.Revert.Message", Path.GetFileName(path)),
                _services.Localizer["Dialog.Revert.Title"],
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var content = _services.Files.Open(path);
            tab.ReplaceDocument(content.Document, path);
            tab.StatusText = path;
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "RevertFile");
            MessageBox.Show(
                ex.Message,
                _services.Localizer["App.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    /// <summary>重命名磁盘上的脚本文件，并把标签页指向新路径。</summary>
    public void Rename()
    {
        var tab = _host.SelectedTab;
        if (tab?.FilePath is not { } path || PromptNewPath(path) is not { } newPath)
        {
            return;
        }

        try
        {
            File.Move(path, newPath);
            _services.Files.AddRecentFile(newPath);
            tab.ReplaceDocument(tab.Document, newPath);
            _host.RefreshExplorer();
            tab.StatusText = newPath;
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "RenameFile");
            MessageBox.Show(
                ex.Message,
                _services.Localizer["Dialog.Rename.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    /// <summary>弹出重命名对话框并校验目标路径；取消或输入非法时返回 null。</summary>
    private string? PromptNewPath(string path)
    {
        var dialog = new RenameDialog(
            Path.GetFileName(path),
            _services.Localizer["Dialog.Rename.Title"],
            _services.Localizer["Dialog.Rename.Prompt"]) { Owner = Application.Current?.MainWindow };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        var newName = dialog.NewName;
        if (string.IsNullOrWhiteSpace(newName) || newName == Path.GetFileName(path))
        {
            return null;
        }

        if (!Path.HasExtension(newName))
        {
            newName += Path.GetExtension(path);
        }

        var newPath = Path.Combine(Path.GetDirectoryName(path)!, newName);
        if (File.Exists(newPath))
        {
            MessageBox.Show(
                _services.Localizer.Format("Dialog.Rename.Exists", newName),
                _services.Localizer["Dialog.Rename.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return null;
        }

        return newPath;
    }
}
