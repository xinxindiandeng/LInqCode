using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using LinqCode.Abstractions.Updates;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Core.Tools;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 工具与运维窗口：正则求值器 / 密码管理器 / 进程与错误诊断 / 检查更新。
/// </summary>
/// <remarks>
/// 四个工具各自独立，合成一个窗口只是少开四份窗口骨架；菜单项通过
/// <c>selectedTab</c> 直达对应页签。
/// </remarks>
public partial class ToolsWindow : Window
{
    private readonly ArcConnectionService? _connections;
    private readonly IUpdateService? _updates;

    /// <summary>XAML 运行时加载要求公开无参构造。</summary>
    public ToolsWindow()
        : this(null, null)
    {
    }

    public ToolsWindow(ArcConnectionService? connections, IUpdateService? updates, int selectedTab = 0)
    {
        InitializeComponent();
        _connections = connections;
        _updates = updates;

        ErrorList.SelectionChanged += (_, _) =>
        {
            ErrorDetailText.Text = ErrorList.SelectedItem is ErrorRow row ? row.Record.Detail : string.Empty;
        };

        if (selectedTab >= 0 && selectedTab < Tabs.ItemCount)
        {
            Tabs.SelectedIndex = selectedTab;
        }

        ReloadPasswords();
        ReloadProcesses();
        ReloadErrors();
    }

    private static string T(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    // ------------------------------------------------------------------ 正则

    private void OnRegexEvaluateClick(object? sender, RoutedEventArgs e)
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
            ? ArcLocalizationHub.Current?.Format("Tools.Regex.Count", result.Count) ?? $"{result.Count} 处匹配"
            : result.Error;
        RegexReplacementPreview.Text = result.Replacement is { } preview
            ? T("Tools.Regex.Replaced", "替换预览：") + preview
            : string.Empty;
    }

    // ------------------------------------------------------------------ 密码

    private void OnPasswordsRefreshClick(object? sender, RoutedEventArgs e) => ReloadPasswords();

    private async void OnPasswordDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_connections is null || PasswordList.SelectedItem is not ArcConnection connection)
        {
            PasswordStatusText.Text = T("Tools.Password.Select", "请先选择一个连接。");
            return;
        }

        if (!await ConfirmAsync(
                ArcLocalizationHub.Current?.Format("Tools.Password.Confirm", connection.Name)
                ?? $"清除“{connection.Name}”保存的密码？"))
        {
            return;
        }

        await _connections.ClearPasswordAsync(connection);
        ReloadPasswords();
        PasswordStatusText.Text = ArcLocalizationHub.Current?.Format("Tools.Password.Cleared", connection.Name)
            ?? $"已清除“{connection.Name}”的密码。";
    }

    private void ReloadPasswords()
    {
        var items = _connections?.Connections
            .Where(connection => connection.HasPasswordReference)
            .ToList();
        PasswordList.ItemsSource = items;
        PasswordStatusText.Text = items is { Count: 0 }
            ? T("Tools.Password.Empty", "没有保存的密码。")
            : string.Empty;
    }

    // ------------------------------------------------------------------ 诊断

    private void OnProcessRefreshClick(object? sender, RoutedEventArgs e) => ReloadProcesses();

    private async void OnProcessKillClick(object? sender, RoutedEventArgs e)
    {
        if (ProcessList.SelectedItem is not ProcessRow row)
        {
            ProcessStatusText.Text = T("Tools.Diagnostics.SelectProcess", "请先选择一个进程。");
            return;
        }

        if (!await ConfirmAsync(
                ArcLocalizationHub.Current?.Format("Tools.Diagnostics.ConfirmKill", row.Info.Name, row.Info.Id)
                ?? $"结束进程 {row.Info.Name}（PID {row.Info.Id}）？"))
        {
            return;
        }

        ProcessStatusText.Text = ProcessSnapshot.TryKill(row.Info.Id, out var error)
            ? ArcLocalizationHub.Current?.Format("Tools.Diagnostics.Killed", row.Info.Id) ?? $"已结束 PID {row.Info.Id}。"
            : error;
        ReloadProcesses();
    }

    private void ReloadProcesses()
    {
        var names = ShowAllProcessesBox.IsChecked == true
            ? null
            : new[] { "LinqCode.Arc", "LinqCode.App", "LinqCode.Host", "LinqCode.Cli" };
        ProcessList.ItemsSource = ProcessSnapshot.Capture(names).Select(info => new ProcessRow(info)).ToList();
    }

    private void ReloadErrors() =>
        ErrorList.ItemsSource = ArcExceptionLog.Recent.Select(record => new ErrorRow(record)).ToList();

    // ------------------------------------------------------------------ 更新

    private void OnCheckUpdatesClick(object? sender, RoutedEventArgs e) =>
        _ = RunUpdateAsync(download: false);

    private void OnDownloadUpdateClick(object? sender, RoutedEventArgs e) =>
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

    // ------------------------------------------------------------------ 确认框

    /// <summary>极简确认框：Arc 没有 MessageBox，破坏性操作至少要问一句。</summary>
    private async Task<bool> ConfirmAsync(string message)
    {
        var result = false;
        var ok = new Button { Content = T("Dialog.Confirm", "确定") };
        var cancel = new Button { Content = T("Dialog.Cancel", "取消") };
        var dialog = new Window
        {
            Title = T("Tools.Confirm.Title", "确认"),
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(18, 16),
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { ok, cancel },
                    },
                },
            },
        };

        ok.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this).ConfigureAwait(true);
        return result;
    }

    /// <summary>正则结果行：整段匹配 + 捕获组摘要。</summary>
    private sealed record RegexRow(string Text, string Groups)
    {
        public override string ToString() =>
            Groups.Length == 0 ? Text : $"{Text}    [{Groups}]";
    }

    private sealed record ProcessRow(ProcessInfo Info)
    {
        public override string ToString() =>
            $"{Info.Name}  (PID {Info.Id})  {Info.WorkingSetBytes / 1024 / 1024} MB";
    }

    private sealed record ErrorRow(ArcExceptionRecord Record)
    {
        public override string ToString() =>
            $"{Record.Timestamp:yyyy-MM-dd HH:mm:ss}  [{Record.Source}]  {Record.Message}";
    }
}
