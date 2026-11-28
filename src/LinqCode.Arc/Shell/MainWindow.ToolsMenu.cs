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
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    /// <summary>
    /// 设置：主题 / 字号 / 换行 / 行号 / 结果面板显隐立即生效，
    /// 语言 / 隔离 / 超时 / 结果行数上限是启动期配置，弹窗里带「需重启」徽标。
    /// </summary>
    private void OnOptionsClick(object? sender, RoutedEventArgs e) => OpenSettings(null);

    private void OnRegexTesterClick(object? sender, RoutedEventArgs e) => OpenTools(0);

    private void OnPasswordManagerClick(object? sender, RoutedEventArgs e) => OpenTools(1);

    private void OnProcessMonitorClick(object? sender, RoutedEventArgs e) => OpenTools(2);

    private void OnDiagnosticsClick(object? sender, RoutedEventArgs e) => OpenTools(2);

    private void OnCheckUpdatesClick(object? sender, RoutedEventArgs e) => OpenTools(3);

    /// <summary>工具窗口按页签直达：0 正则 / 1 密码 / 2 诊断 / 3 更新。</summary>
    private void OpenTools(int tab) =>
        _ = new ToolsWindow(_shell?.Connections, _shell?.Updates, tab).ShowDialog(this);

    private async void OpenSettings(string? initialSearch)
    {
        if (_shell is not { Preferences: { } session } shell)
        {
            return;
        }

        var dialog = new SettingsDialog(session.Current, initialSearch);

        // 弹窗里的「应用」当场生效（切主题、调字号都要能立刻看到），并立即落盘一次。
        dialog.Applied += (_, preferences) =>
            shell.ApplySettings(preferences, ResolveDarkTheme(preferences.Theme));

        await dialog.ShowDialog<bool>(this).ConfigureAwait(true);
    }

    /// <summary>主题字符串 → 具体明暗；<c>system</c> 跟随平台当前配色。</summary>
    private static bool ResolveDarkTheme(string theme) => theme switch
    {
        "dark" => true,
        "light" => false,
        _ => Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant
            == Avalonia.Platform.PlatformThemeVariant.Dark,
    };

    private void OnShortcutsClick(object? sender, RoutedEventArgs e) =>
        new ShortcutsDialog().ShowDialog(this);

    private void OnHelpCenterClick(object? sender, RoutedEventArgs e) =>
        new HelpDialog().ShowDialog(this);

    private void OnHelpCommandLineClick(object? sender, RoutedEventArgs e) =>
        new HelpDialog("cli").ShowDialog(this);

    private void OnHelpPrivacyClick(object? sender, RoutedEventArgs e) =>
        new HelpDialog("privacy").ShowDialog(this);

    private void OnHelpFeedbackClick(object? sender, RoutedEventArgs e) =>
        new FeedbackDialog().ShowDialog(this);

    private void OnAboutClick(object? sender, RoutedEventArgs e)
    {
        var text = new TextBlock
        {
            Text = ArcLocalizationHub.Current?["Dialog.About.Text"]
                ?? "LinqCode —— 基于项目文档、运行于 .NET 10 的查询工作台，参考 LINQPad。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(18, 16),
        };

        var dialog = new Window
        {
            Title = ArcLocalizationHub.Current?["Dialog.About.Title"] ?? "关于",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = text,
        };
        dialog.ShowDialog(this);
    }

}
