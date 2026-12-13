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
    private void OnClearResultsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is { } document)
        {
            document.ClearResults();
            document.ReportStatus(ArcLocalizationHub.Current?["Status.ResultsCleared"] ?? "结果已清空");
        }
    }

    private async void OnReloadPluginsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is not { } shell)
        {
            return;
        }

        await shell.Plugins.LoadAsync(CancellationToken.None).ConfigureAwait(true);
        _shell.Explorer.Reload();
    }

    /// <summary>
    /// 打开脚本目录。用系统文件管理器（资源管理器 / Finder / xdg-open），
    /// 这是「视图 → 资源管理器 → 打开脚本文件夹」与侧栏同一个动作。
    /// </summary>
    private void OnOpenScriptsFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Explorer is not { } explorer)
        {
            return;
        }

        try
        {
            var root = explorer.EnsureScriptsRoot();
            using var process = Process.Start(new ProcessStartInfo(root) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            explorer.Reload();
        }
    }

    // ------------------------------------------------------------------ 插件菜单

    private void OnPluginCommandsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        RefreshPluginMenu();

    /// <summary>
    /// 按当前命令表重建「插件」菜单。
    /// </summary>
    /// <remarks>
    /// 用代码建菜单项而不是 XAML 绑定：<c>MenuItem.CommandParameter</c> 需要把点击参数传回窗口级命令，
    /// 在菜单这种弹出层里相对源（ancestor）经常拿不到窗口；逐个 new 出来的点击处理器最不容易出意外。
    /// </remarks>
    private void RefreshPluginMenu()
    {
        PluginMenu.Items.Clear();

        if (_shell is null || _shell.Plugins.Commands.Count == 0)
        {
            PluginMenu.Items.Add(new MenuItem
            {
                Header = ArcLocalizationHub.Current?["Menu.Tools.NoPlugins"] ?? "（未加载插件）",
                IsEnabled = false,
            });
        }
        else
        {
            foreach (var command in _shell.Plugins.Commands)
            {
                var item = new MenuItem
                {
                    Header = command.Text,
                    IsEnabled = command.CanRun,
                    DataContext = command,
                };
                item.Click += OnPluginCommandClick;
                PluginMenu.Items.Add(item);
            }
        }

        PluginMenu.Items.Add(new Separator());
        var reload = new MenuItem
        {
            Header = ArcLocalizationHub.Current?["Menu.Tools.RescanPlugins"] ?? "重新扫描插件",
        };
        reload.Click += OnReloadPluginsClick;
        PluginMenu.Items.Add(reload);
    }

    private async void OnPluginCommandClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: ArcPluginCommand command } || _shell is not { } shell)
        {
            return;
        }

        try
        {
            await shell.RunPluginAsync(command, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // 懒激活插件在命令触发时才加载：拒绝权限或插件自身抛错都在这里收口并回执状态栏。
            ArcExceptionLog.Write(ex, "PluginCommand");
        }
    }

}
