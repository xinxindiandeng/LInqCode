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
            Process.Start(CreateExplorerStartInfo($"/select,{Quote(path)}"));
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
            // 必须带引号：MyDocuments 被重定向到「C:\Users\John Smith\Documents」这类含空格的路径时，
            // 不带引号 explorer 只会打开第一个词（目录打不开，且不报错）。
            Process.Start(CreateExplorerStartInfo(Quote(path)));
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "OpenScriptsFolder");
        }
    }

    /// <summary>
    /// 构造 explorer 的启动参数。
    /// </summary>
    /// <remarks>
    /// 这里**不能**用 <see cref="ProcessStartInfo.ArgumentList"/>，虽然它是全仓其他地方的统一做法：
    /// <c>UseShellExecute = true</c> 时 .NET 走 <c>ShellExecuteEx</c>，只读
    /// <see cref="ProcessStartInfo.Arguments"/> 字符串，<c>ArgumentList</c> 根本不参与，
    /// 结果是参数被静默丢掉（实测：加了 ArgumentList 后 <c>Arguments</c> 仍为空串，
    /// explorer 会退化成打开「文档」而不是定位到文件）。而改成 <c>UseShellExecute = false</c>
    /// 又要求 explorer.exe 必须在 PATH 里能直接找到，比走 shell 解析脆弱。
    /// <para>
    /// 因此只能在字符串层面防守：<see cref="Quote"/> 拒绝含引号的路径。NTFS 本身禁止
    /// 文件名出现 <c>"</c>，这条校验是把「万一」变成可见失败，而不是把参数注入留给 shell。
    /// </para>
    /// </remarks>
    private static ProcessStartInfo CreateExplorerStartInfo(string arguments) =>
        new("explorer.exe", arguments) { UseShellExecute = true };

    private static string Quote(string path)
    {
        if (path.Contains('"'))
        {
            throw new InvalidOperationException($"路径包含引号，拒绝传给 explorer：{path}");
        }

        return "\"" + path + "\"";
    }
}
