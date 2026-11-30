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
    // 打开：路径/对话框两条入口，以及打开所在文件夹与脚本目录。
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
}
