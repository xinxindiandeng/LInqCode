using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

/// <summary>视图/工具/帮助菜单需要的主视图能力。</summary>
internal interface IShellCommandHost
{
    bool ShowResultsPanel { get; set; }

    string StatusText { get; set; }

    UiPreferences Preferences { get; }

    void SetPreferences(UiPreferences preferences);

    /// <summary>把设置弹窗里「不用重启」的改动就地生效（主题 / 字号 / 换行 / 行号 / 热重载 / 结果面板）。</summary>
    void ApplyPreferences(UiPreferences preferences);

    void NotifyThemeChanged();

    void SetExplorerMode(bool samples);

    CommandRegistry Commands { get; }
}

internal sealed record ShellCommandServices(
    Action<UiPreferences>? SavePreferences,
    ILocalizer Localizer,
    IErrorReporter Reporter,
    Func<string?, string>? FeedbackReport = null,
    IFileDialogService? Dialogs = null);

/// <summary>视图、工具、帮助菜单里的命令实现（主题、结果面板、选项、GC 等）。</summary>
internal sealed class ShellCommandCoordinator
{
    private readonly IShellCommandHost _host;
    private readonly ShellCommandServices _services;

    public ShellCommandCoordinator(IShellCommandHost host, ShellCommandServices services)
    {
        _host = host;
        _services = services;
    }

    public void ShowAbout() =>
        new AboutDialog { Owner = System.Windows.Application.Current?.MainWindow }.ShowDialog();

    /// <summary>帮助中心；<paramref name="topicId"/> 指定初始主题（命令行帮助、隐私信息复用同一窗口）。</summary>
    public void ShowHelp(string? topicId = null) =>
        new HelpDialog(_services.Localizer, topicId)
        {
            Owner = System.Windows.Application.Current?.MainWindow,
        }.ShowDialog();

    public void ShowFeedback() =>
        new FeedbackDialog(_services.Localizer, _services.FeedbackReport, _services.Dialogs)
        {
            Owner = System.Windows.Application.Current?.MainWindow,
        }.ShowDialog();

    public void ShowShortcuts() =>
        System.Windows.MessageBox.Show(
            _services.Localizer["Help.Shortcuts.Text"],
            _services.Localizer["Menu.Help.Shortcuts"],
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Information);

    public void ShowCommandPalette(string? initialQuery = null) =>
        new CommandPaletteDialog(_host.Commands, _services.Localizer, initialQuery)
        {
            Owner = System.Windows.Application.Current?.MainWindow,
        }.ShowDialog();

    public void TriggerGc()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        _host.StatusText = _services.Localizer["Status.GcDone"];
    }

    public void ShowOptions(string? initialSearch = null)
    {
        var dialog = new SettingsDialog(_host.Preferences, initialSearch)
        {
            Owner = System.Windows.Application.Current?.MainWindow,
        };

        // 弹窗里的「应用」就要当场生效，不必等关窗：用户点完应用往往还要看效果。
        // 同一次会话里点多次应用只会重复写同一份配置，落盘由 SettingsStore 覆盖，无副作用。
        dialog.Applied += (_, preferences) =>
        {
            _host.SetPreferences(preferences);
            _host.ApplyPreferences(preferences);
            if (Save("SaveOptions", notify: true))
            {
                _host.StatusText = _services.Localizer["Settings.Dialog.Applied"];
            }
        };

        dialog.ShowDialog();
    }

    public void ToggleTheme()
    {
        var theme = ThemeManager.IsDark ? ThemeManager.Light : ThemeManager.Dark;
        ThemeManager.Apply(theme);
        _host.NotifyThemeChanged();
        _host.SetPreferences(_host.Preferences with { Theme = theme });
        Save("SaveTheme");
    }

    /// <summary>显示或隐藏结果面板，并把选择写回 settings.json。</summary>
    /// <remarks>隐藏不销毁结果内容，再按一次上一次输出还在，不必重跑有副作用的查询。</remarks>
    public void ToggleResultsPanel()
    {
        _host.ShowResultsPanel = !_host.ShowResultsPanel;
        _host.SetPreferences(_host.Preferences with { ShowResultsPanel = _host.ShowResultsPanel });
        Save("SaveResultsPanel");
    }

    public void ShowMyScripts() => _host.SetExplorerMode(false);

    public void ShowSamplesMenu() => _host.SetExplorerMode(true);

    private bool Save(string scope, bool notify = false)
    {
        try
        {
            _services.SavePreferences?.Invoke(_host.Preferences);
            return true;
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, scope);
            if (notify)
            {
                System.Windows.MessageBox.Show(
                    ex.Message,
                    _services.Localizer["App.Title"],
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }

            return false;
        }
    }
}
