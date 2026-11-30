using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Text;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

public partial class MenuBar : UserControl
{
    // 运行相关：菜单按钮路由、跑主查询、编辑 MyExtensions、加 xunit 支持、跑测试、ILSpy 反射。
    private void OnMenuButtonClick(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button)
        {
            return;
        }

        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>Script 菜单「运行 MainN()」：指定入口跑当前标签，其余与 F5 同一路径。</summary>
    private async void OnRunMainClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string entry } && DataContext is MainViewModel viewModel)
        {
            await viewModel.RunEntryAsync(entry);
        }
    }

    /// <summary>「My Extensions」：打开（必要时先建模板）扩展库脚本。</summary>
    private void OnEditMyExtensionsClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        try
        {
            viewModel.OpenFile(MyExtensionsPaths.EnsureTemplate());
            viewModel.StatusText = LocalizationHub.Current?["Status.MyExtensionsOpened"] ?? "已打开 My Extensions";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            viewModel.ReportUiError(ex, "MyExtensions");
        }
    }

    /// <summary>「添加 XUnit 测试支持」：补 xunit 引用与命名空间，并插入 RunTests 入口。</summary>
    private void OnAddXunitSupportClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || viewModel.SelectedTab is not { } tab)
        {
            return;
        }

        tab.EditHeader(header => XunitSupport.Enable(header));
        if (ActiveEditor() is { } editor
            && !editor.Text.Contains("Util.RunTests()", StringComparison.Ordinal))
        {
            editor.InsertTextAtEnd("\n\n" + XunitSupport.HelperSnippet + "\n");
        }

        viewModel.StatusText = LocalizationHub.Current?["Status.XunitEnabled"] ?? "已添加 XUnit 测试支持";
    }

    /// <summary>「运行 XUnit 测试」：按固定入口 RunTests 跑当前查询。</summary>
    private async void OnRunXunitTestsClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        await viewModel.RunEntryAsync(XunitSupport.EntryPoint);
    }

    /// <summary>「在 ILSpy 中查看」：菜单与快捷键共用一个命令。</summary>
    private void OnReflectInILSpyClicked(object sender, System.Windows.RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.ReflectInILSpyCommand.Execute(null);
}
