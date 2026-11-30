using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Explorer;

namespace LinqCode.Arc.Shell;

public partial class ExplorerPane : UserControl
{
    // 脚本区：打开目录、双击开脚本/开样例、样例的打开并运行。
    /// <summary>打开脚本目录。用系统默认文件管理器，不自己实现浏览窗口。</summary>
    private void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Shell?.Explorer is not { } explorer)
        {
            return;
        }

        try
        {
            var root = explorer.EnsureScriptsRoot();
            // UseShellExecute 在三个系统上都会交给桌面外壳（资源管理器 / Finder / xdg-open）。
            using var process = Process.Start(new ProcessStartInfo(root) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 没有桌面外壳（服务器/无头环境）时不应崩：只是打不开文件夹而已。
            explorer.Reload();
        }
    }

    private void OnScriptDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Shell is not { } shell || sender is not ListBox list || list.SelectedItem is not ExploredScript script)
        {
            return;
        }

        shell.OpenScript(script);
    }

    private void OnSampleDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Shell is not { } shell || sender is not TreeView tree || tree.SelectedItem is not ArcSampleNode node)
        {
            return;
        }

        shell.OpenSample(node);
    }

    /// <summary>示例文件右键「打开并运行」；分类目录没有可运行的正文，不弹菜单。</summary>
    private void OnSamplePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(SampleTree).Properties.IsRightButtonPressed ||
            e.Source is not Visual visual ||
            visual.FindAncestorOfType<TreeViewItem>() is not { DataContext: ArcSampleNode { IsFile: true } node } container)
        {
            return;
        }

        container.IsSelected = true;
        var menu = new MenuFlyout();
        menu.Items.Add(CreateMenuItem(L("Explorer.OpenAndRun", "Open and Run"),
            () => _ = OpenAndRunAsync(node)));
        menu.ShowAt(container);
        e.Handled = true;
    }

    private async Task OpenAndRunAsync(ArcSampleNode node)
    {
        if (Shell is not { } shell || shell.OpenSample(node) is not { } document)
        {
            return;
        }

        await document.RunAsync().ConfigureAwait(true);
    }
}
