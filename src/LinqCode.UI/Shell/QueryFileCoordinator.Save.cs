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
    // 保存：保存/另存/保存全部都收敛到 SaveTo；PickSavePath 是唯一的路径询问点。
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
