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

/// <summary>
/// 资源管理器的交互：页签切换、打开脚本目录、双击打开脚本/示例。
/// </summary>
/// <remarks>
/// 这些动作都是「界面知道怎么把服务层的调用串起来」的事，所以放在视图层而非服务层；
/// 服务层只提供 <c>ReadScript</c> / <c>EnsureScriptsRoot</c> 这种单一职责的入口。
/// </remarks>
public partial class ExplorerPane : UserControl
{
    public ExplorerPane()
    {
        InitializeComponent();
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;

    private void OnMyScriptsClick(object? sender, RoutedEventArgs e)
    {
        if (Shell is { } shell)
        {
            shell.IsSamples = false;
        }
    }

    private void OnSamplesClick(object? sender, RoutedEventArgs e)
    {
        if (Shell is { } shell)
        {
            shell.IsSamples = true;
        }
    }

    private void OnRefreshSchemaClick(object? sender, RoutedEventArgs e) => Shell?.RefreshSchema();

    private Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;

    private static string L(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    private void OnManageClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control anchor)
        {
            ShowSchemaMenu(anchor, SchemaTree.SelectedItem as ArcSchemaNode);
        }
    }
}
