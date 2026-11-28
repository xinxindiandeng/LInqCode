using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Tools;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>工具窗口的四个页签，顺序与 XAML 中的 TabItem 一致。</summary>
public enum ToolsTab
{
    Regex = 0,
    Password = 1,
    Diagnostics = 2,
    Updates = 3,
}

/// <summary>
/// 工具与运维窗口：正则求值器 / 密码管理器 / 进程与错误诊断 / 检查更新。
/// </summary>
/// <remarks>
/// 四个工具各自独立，合成一个窗口只是少开四份窗口骨架；菜单项通过
/// <paramref name="tab"/> 直达对应页签。判定逻辑都在内核（<see cref="RegexTester"/>、
/// <see cref="ProcessSnapshot"/>、<see cref="IUpdateService"/>），这里只做画面与调用。
/// </remarks>
public partial class ToolsWindow : Window
{
    private readonly IConnectionRepository? _connections;
    private readonly IUpdateService? _updates;
    private readonly IDiagnosticsQuery? _diagnostics;

    /// <summary>XAML 运行时加载要求公开无参构造。</summary>
    public ToolsWindow()
        : this(ToolsTab.Regex, null, null, null)
    {
    }

    public ToolsWindow(
        ToolsTab tab,
        IConnectionRepository? connections,
        IUpdateService? updates,
        IDiagnosticsQuery? diagnostics = null)
    {
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _connections = connections;
        _updates = updates;
        _diagnostics = diagnostics;

        Tabs.SelectedIndex = (int)tab;

        ReloadPasswords();
        ReloadProcesses();
        ReloadErrors();
    }

    private static string T(string key, string fallback, params object[] args)
    {
        var localizer = LocalizationHub.Current;
        if (args.Length == 0)
        {
            return localizer?[key] ?? fallback;
        }

        return localizer?.Format(key, args) ?? fallback;
    }

    // ------------------------------------------------------------------ 正则

    private void OnRegexEvaluateClick(object sender, RoutedEventArgs e)
    {
        var options = RegexOptions.None;
        if (RegexIgnoreCaseBox.IsChecked == true)
        {
            options |= RegexOptions.IgnoreCase;
        }

        if (RegexMultilineBox.IsChecked == true)
        {
            options |= RegexOptions.Multiline;
        }

        var replacement = string.IsNullOrEmpty(RegexReplacementBox.Text) ? null : RegexReplacementBox.Text;
        var result = RegexTester.Evaluate(RegexPatternBox.Text, RegexInputBox.Text, replacement, options);

        RegexResultList.ItemsSource = result.Matches
            .Select(match => new RegexRow(
                $"#{match.Index}..{match.Index + match.Length}  {match.Value}",
                string.Join("  ", match.Groups.Skip(1).Select(group => $"{group.Name}={group.Value}"))))
            .ToList();

        RegexStatusText.Text = result.IsValid
            ? T("Tools.Regex.Count", "{0} 处匹配", result.Count)
            : result.Error;
        RegexReplacementPreview.Text = result.Replacement is { } preview
            ? T("Tools.Regex.Replaced", "替换预览：") + preview
            : string.Empty;
    }

    // ------------------------------------------------------------------ 密码

    private void OnPasswordsRefreshClick(object sender, RoutedEventArgs e) => ReloadPasswords();

    private async void OnPasswordDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_connections is null || PasswordList.SelectedItem is not ConnectionRow row)
        {
            PasswordStatusText.Text = T("Tools.Password.Select", "请先选择一个连接。");
            return;
        }

        if (!Confirm(T("Tools.Password.Confirm", $"清除“{row.Info.Name}”保存的密码？", row.Info.Name)))
        {
            return;
        }

        try
        {
            await _connections.ClearPasswordAsync(row.Info.Id);
            ReloadPasswords();
            PasswordStatusText.Text = T("Tools.Password.Cleared", $"已清除“{row.Info.Name}”的密码。", row.Info.Name);
        }
        catch (Exception ex)
        {
            PasswordStatusText.Text = ex.Message;
        }
    }

    private void ReloadPasswords()
    {
        var items = _connections?.Connections
            .Where(connection => !string.IsNullOrEmpty(connection.PasswordRef))
            .Select(connection => new ConnectionRow(connection))
            .ToList();
        PasswordList.ItemsSource = items;
        PasswordStatusText.Text = items is { Count: 0 }
            ? T("Tools.Password.Empty", "没有保存的密码。")
            : string.Empty;
    }

    // ------------------------------------------------------------------ 诊断

    private void OnProcessRefreshClick(object sender, RoutedEventArgs e) => ReloadProcesses();

    private void OnProcessKillClick(object sender, RoutedEventArgs e)
    {
        if (ProcessList.SelectedItem is not ProcessRow row)
        {
            ProcessStatusText.Text = T("Tools.Diagnostics.SelectProcess", "请先选择一个进程。");
            return;
        }

        if (!Confirm(T(
                "Tools.Diagnostics.ConfirmKill",
                $"结束进程 {row.Info.Name}（PID {row.Info.Id}）？",
                row.Info.Name,
                row.Info.Id)))
        {
            return;
        }

        ProcessStatusText.Text = ProcessSnapshot.TryKill(row.Info.Id, out var error)
            ? T("Tools.Diagnostics.Killed", $"已结束 PID {row.Info.Id}。", row.Info.Id)
            : error;
        ReloadProcesses();
    }

    private void ReloadProcesses()
    {
        var names = ShowAllProcessesBox.IsChecked == true
            ? null
            : new[] { "LinqCode.Arc", "LinqCode.App", "LinqCode.Host", "LinqCode.Cli" };
        ProcessList.ItemsSource = ProcessSnapshot.Capture(names)
            .Select(info => new ProcessRow(info))
            .ToList();
    }

    private void OnErrorSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ErrorDetailText.Text = ErrorList.SelectedItem is ErrorRow row
            ? row.Report.StackTrace ?? row.Report.Message
            : string.Empty;

    private void ReloadErrors() =>
        ErrorList.ItemsSource = _diagnostics?
            .Recent(50)
            .Select(report => new ErrorRow(report))
            .ToList();

    // ------------------------------------------------------------------ 更新

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e) =>
        _ = RunUpdateAsync(download: false);

    private void OnDownloadUpdateClick(object sender, RoutedEventArgs e) =>
        _ = RunUpdateAsync(download: true);

    private async Task RunUpdateAsync(bool download)
    {
        if (_updates is null)
        {
            UpdateStepsText.Text = T("Tools.Update.NotConfigured", "更新服务未装配。");
            return;
        }

        CheckUpdateButton.IsEnabled = false;
        DownloadUpdateButton.IsEnabled = false;
        UpdateStepsText.Text = T("Tools.Update.Running", "正在检查更新…");
        try
        {
            var report = download
                ? await _updates.DownloadAndStageAsync()
                : await _updates.CheckAsync();
            UpdateStepsText.Text = string.Join(Environment.NewLine, report.Steps);
        }
        catch (Exception ex)
        {
            UpdateStepsText.Text = T("Tools.Update.Failed", "检查更新失败：") + ex.Message;
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
            DownloadUpdateButton.IsEnabled = true;
        }
    }

    // ------------------------------------------------------------------ 辅助

    private static bool Confirm(string message) =>
        MessageBox.Show(
            message,
            T("Tools.Confirm.Title", "确认"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;

    /// <summary>正则结果行：整段匹配 + 捕获组摘要。</summary>
    private sealed record RegexRow(string Text, string Groups)
    {
        public override string ToString() => Groups.Length == 0 ? Text : $"{Text}    [{Groups}]";
    }

    /// <summary>密码管理器里的连接行；只显示名称与驱动。</summary>
    private sealed record ConnectionRow(ConnectionInfo Info)
    {
        public override string ToString() => $"{Info.Name}  ({Info.DriverId})";
    }

    private sealed record ProcessRow(ProcessInfo Info)
    {
        public override string ToString() =>
            $"{Info.Name}  (PID {Info.Id})  {Info.WorkingSetBytes / 1024 / 1024} MB";
    }

    private sealed record ErrorRow(ErrorReport Report)
    {
        public override string ToString() =>
            $"{Report.Timestamp:yyyy-MM-dd HH:mm:ss}  [{Report.Source}]  {Report.Message}";
    }
}
