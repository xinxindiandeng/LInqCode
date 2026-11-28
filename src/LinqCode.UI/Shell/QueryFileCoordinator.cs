using System.Diagnostics;
using System.IO;
using System.Windows;
using LinqCode.Abstractions.Execution;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Shell;

internal sealed record TabDocumentServices(
    IQueryFileService Files,
    IFileDialogService Dialogs,
    ILocalizer Localizer,
    IErrorReporter Reporter);

/// <summary>文件打开 / 保存 / 重命名 / 定位等与磁盘交互的命令。</summary>
internal sealed class QueryFileCoordinator
{
    private readonly TabDocumentCoordinator _tabs;
    private readonly ITabDocumentHost _host;
    private readonly TabDocumentServices _services;

    public QueryFileCoordinator(
        TabDocumentCoordinator tabs,
        ITabDocumentHost host,
        TabDocumentServices services)
    {
        _tabs = tabs;
        _host = host;
        _services = services;
    }

    public void Open(string path)
    {
        try
        {
            var existing = _host.Tabs.FirstOrDefault(tab =>
                string.Equals(tab.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                _host.SelectedTab = existing;
                return;
            }

            var content = _services.Files.Open(path);
            var tab = _tabs.Add(content.Document, path);
            _services.Files.AddRecentFile(path);
            _host.RefreshExplorer();
            tab.StatusText = path;
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "OpenFile");
            MessageBox.Show(
                _services.Localizer.Format("Error.OpenFailed", ex.Message),
                _services.Localizer["App.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    public Task OpenViaDialogAsync()
    {
        var title = _services.Localizer["Dialog.OpenQuery"];
        var filter = string.Join(
            '|',
            title + " (*.linq)|*.linq",
            "C# (*.cs)|*.cs",
            _services.Localizer["Dialog.Filter.AllFiles"]);
        var path = _services.Dialogs.PickOpenFile(title, filter);
        if (path is not null)
        {
            Open(path);
        }

        return Task.CompletedTask;
    }

    public Task SaveAsync()
    {
        var tab = _host.SelectedTab;
        if (tab is null)
        {
            return Task.CompletedTask;
        }

        if (string.IsNullOrEmpty(tab.FilePath))
        {
            return SaveAsAsync();
        }

        SaveTo(tab, tab.FilePath);
        return Task.CompletedTask;
    }

    public Task SaveAsAsync()
    {
        var tab = _host.SelectedTab;
        if (tab is null)
        {
            return Task.CompletedTask;
        }

        if (PickSavePath(tab) is { } path)
        {
            SaveTo(tab, path);
        }

        return Task.CompletedTask;
    }

    /// <summary>保存指定标签页（关闭前确认用）；返回 false 表示用户取消或保存失败，调用方不应继续关闭。</summary>
    public bool TrySave(QueryTabViewModel tab)
    {
        if (!string.IsNullOrEmpty(tab.FilePath))
        {
            return SaveTo(tab, tab.FilePath);
        }

        return PickSavePath(tab) is { } path && SaveTo(tab, path);
    }

    private string? PickSavePath(QueryTabViewModel tab)
    {
        var title = _services.Localizer["Dialog.SaveQuery"];
        var filter = title + " (*.linq)|*.linq|" + _services.Localizer["Dialog.Filter.AllFiles"];
        return _services.Dialogs.PickSaveFile(title, filter, tab.FilePath);
    }

    public async Task SaveAllAsync()
    {
        foreach (var tab in _host.Tabs.Where(tab => tab.IsDirty).ToList())
        {
            if (!_host.Tabs.Contains(tab))
            {
                continue;
            }

            _host.SelectedTab = tab;
            if (string.IsNullOrEmpty(tab.FilePath))
            {
                await SaveAsAsync().ConfigureAwait(true);
            }
            else
            {
                SaveTo(tab, tab.FilePath);
            }
        }
    }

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

    public void OpenContainingFolder()
    {
        if (_host.SelectedTab?.FilePath is not { } path)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "OpenContainingFolder");
        }
    }

    public void OpenScriptsFolder()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "LINQPad Scripts");
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "OpenScriptsFolder");
        }
    }

    private bool SaveTo(QueryTabViewModel tab, string path)
    {
        try
        {
            if (!Path.HasExtension(path))
            {
                path += ".linq";
            }

            _services.Files.Save(path, tab.Document);
            tab.ReplaceDocument(tab.Document, path);
            _services.Files.AddRecentFile(path);
            _host.RefreshExplorer();
            _host.StatusText = _services.Localizer["Status.Ready"];
            return true;
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "SaveFile");
            MessageBox.Show(
                ex.Message,
                _services.Localizer["App.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
    }
}
