using Lp.Diagnostics.ErrorReporting;
using Lp.Localization;
using Lp.UI.Commands;
using Lp.UI.Dialogs;
using Lp.UI.Themes;

namespace Lp.UI.Shell;

/// <summary>视图/工具/帮助菜单需要的主视图能力。</summary>
internal interface IShellCommandHost
{
    bool ShowResultsPanel { get; set; }

    string StatusText { get; set; }

    UiPreferences Preferences { get; }

    void SetPreferences(UiPreferences preferences);

    void NotifyThemeChanged();

    void SetExplorerMode(bool samples);

    CommandRegistry Commands { get; }
}

internal sealed record ShellCommandServices(
    Action<UiPreferences>? SavePreferences,
    ILocalizer Localizer,
    IErrorReporter Reporter);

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

    public void ShowOptions()
    {
        var dialog = new OptionsDialog(_host.Preferences) { Owner = System.Windows.Application.Current?.MainWindow };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _host.SetPreferences(dialog.Preferences);
        // 选项对话框里也能改"显示结果面板"，保存后立刻对所有标签页生效。
        _host.ShowResultsPanel = dialog.Preferences.ShowResultsPanel;
        if (Save("SaveOptions", notify: true))
        {
            _host.StatusText = _services.Localizer["Dialog.Options.RestartNote"];
        }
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
