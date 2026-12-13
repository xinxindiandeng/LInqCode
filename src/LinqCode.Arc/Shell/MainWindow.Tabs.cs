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
using LinqCode.Core.Queries;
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
    /// 离屏验收用：取第 <paramref name="index"/> 个标签在窗口坐标里的中心点。
    /// </summary>
    /// <remarks>
    /// 不写死坐标：标签宽度随标题文字变，窗口布局一改（比如加上资源管理器）整体就会位移，
    /// 硬编码的点会指到空白处，测试却「通过」了——那种假绿比失败更难查。
    /// </remarks>

    internal Point? GetTabCenter(int index)
    {
        if (TabStrip.ContainerFromIndex(index) is not Control container
            || container.Bounds.Width <= 0
            || container.Bounds.Height <= 0)
        {
            return null;
        }

        // 取「宽中心、高 35%」而不是正中心：标签条装不下时会出一条横向滚动条，
        // 它盖在标签下沿约 14px 上（Fluent 的 overlay 滚动条照样吃指针），
        // 点正中心在标签多到溢出时会落到滚动条上，表现为「点了没反应」。
        return container.TranslatePoint(
            new Point(container.Bounds.Width / 2, container.Bounds.Height * 0.35),
            this);
    }

    /// <summary>
    /// 标签条的点击统一在这里处理：从命中的控件往上找 DataContext，
    /// 这样标签模板里不用给每个子元素挂事件，也不会和关闭按钮的命令打架。
    /// </summary>
    private void OnTabStripPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_shell is null || e.Source is not Control source || source.DataContext is not ArcDocument document)
        {
            return;
        }

        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed)
        {
            // 中键关标签是编辑器里的肌肉记忆，顺手接上。
            _ = _shell.Documents.CloseAsync(document);
            return;
        }

        if (properties.IsLeftButtonPressed)
        {
            _shell.Documents.Select(document);
        }
    }

    // ------------------------------------------------------------------ 菜单

    private void OnLanguageClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string language } && _shell?.Documents.SelectedDocument is { } document)
        {
            document.Language = language;
        }
    }

    private async void OnCancelAndRunClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is { } document)
        {
            await document.CancelAndRunAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Script 菜单「运行 MainN()」：指定入口跑当前文档，其余与 F5 同一路径。</summary>
    private void OnRunMainClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string entry } && _shell?.Documents.SelectedDocument is { } document)
        {
            _ = document.RunEntryAsync(entry);
        }
    }

    /// <summary>「基准所选代码」：把选区包进 Util.Benchmark 并替换选区。</summary>
    private void OnBenchmarkSelectionClick(object? sender, RoutedEventArgs e)
    {
        if (ActiveDocumentPane() is not { } pane)
        {
            return;
        }

        var wrapped = pane.WrapSelectionInBenchmark();
        (_shell?.Documents.SelectedDocument)?.ReportStatus(wrapped
            ? ArcLocalizationHub.Current?["Status.BenchmarkWrapped"] ?? "已把所选代码包进基准测试"
            : ArcLocalizationHub.Current?["Status.NothingSelected"] ?? "请先选中要基准的代码");
    }

    /// <summary>「My Extensions」：打开（必要时先建模板）扩展库脚本。</summary>
    private void OnEditMyExtensionsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is not { } shell)
        {
            return;
        }

        try
        {
            shell.Documents.OpenFile(MyExtensionsPaths.EnsureTemplate());
            shell.Documents.SelectedDocument?.ReportStatus(
                ArcLocalizationHub.Current?["Status.MyExtensionsOpened"] ?? "已打开 My Extensions");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            shell.Documents.SelectedDocument?.ReportStatus(
                ArcLocalizationHub.Current?["Status.MyExtensionsFailed"] ?? "无法打开 My Extensions");
        }
    }

    /// <summary>「跳到执行点」：滚到当前暂停行（与双击调用栈同一套导航语义）。</summary>
    private void OnJumpToExecutionPointClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is { ExecutionLine: > 0 } document)
        {
            document.RequestNavigation(document.ExecutionLine);
        }
    }

    /// <summary>「还原 NuGet 依赖」：只还原头部引用，不运行查询；缓存命中时不联网。</summary>
    private async void OnRestoreNuGetClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        if (document.EffectiveNuGetReferences.Count == 0)
        {
            document.ReportStatus(ArcLocalizationHub.Current?["Status.NoNuGetReferences"]
                ?? "本脚本没有 NuGet 引用");
            return;
        }

        try
        {
            var restored = await document.RestoreNuGetAsync().ConfigureAwait(true);
            document.ReportStatus(ArcLocalizationHub.Current?.Format("Status.NuGetRestored", restored.Count)
                ?? $"已还原 {restored.Count} 个 NuGet 引用");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            document.ReportStatus(ArcLocalizationHub.Current?.Format("Status.NuGetRestoreFailed", ex.Message)
                ?? $"NuGet 还原失败：{ex.Message}");
        }
    }

    /// <summary>「取消所有脚本」：Arc 的文档各跑各的，逐个取消；WPF 单次运行架构没有这条。</summary>
    private void OnCancelAllScriptsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.Documents is not { } documents)
        {
            return;
        }

        var running = documents.Where(document => document.IsRunning).ToList();
        if (running.Count == 0)
        {
            _shell.Documents.SelectedDocument?.ReportStatus(
                ArcLocalizationHub.Current?["Status.NothingRunning"] ?? "没有正在运行的脚本");
            return;
        }

        foreach (var document in running)
        {
            _ = document.CancelAsync();
        }

        _shell.Documents.SelectedDocument?.ReportStatus(
            ArcLocalizationHub.Current?.Format("Status.CancelledScripts", running.Count)
            ?? $"已取消 {running.Count} 个脚本");
    }

    /// <summary>「添加 XUnit 测试支持」：补 xunit 引用与命名空间，并插入 RunTests 入口。</summary>
    private void OnAddXunitSupportClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        document.EditHeader(header => XunitSupport.Enable(header));
        ActiveDocumentPane()?.AppendRunTestsHelper();
        document.ReportStatus(ArcLocalizationHub.Current?["Status.XunitEnabled"] ?? "已添加 XUnit 测试支持");
    }

    /// <summary>「运行 XUnit 测试」：按固定入口 RunTests 跑当前查询。</summary>
    private void OnRunXunitTestsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is { } document)
        {
            _ = document.RunEntryAsync(XunitSupport.EntryPoint);
        }
    }

    /// <summary>「在 ILSpy 中查看」：打开当前查询最近一次编译产物。</summary>
    private void OnReflectInILSpyClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        if (ILSpyLocator.Find() is not { } executable)
        {
            document.ReportStatus(ArcLocalizationHub.Current?["Status.ILSpyUnavailable"] ?? "本机没有找到 ILSpy");
            return;
        }

        if (string.IsNullOrEmpty(document.CompiledAssemblyPath))
        {
            document.ReportStatus(ArcLocalizationHub.Current?["Status.ILSpyNeedsRun"] ?? "请先运行一次查询");
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable, $"\"{document.CompiledAssemblyPath}\"")
            {
                UseShellExecute = true,
            });
            document.ReportStatus(ArcLocalizationHub.Current?["Status.ILSpyLaunched"] ?? "已在 ILSpy 中打开");
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            document.ReportStatus(ArcLocalizationHub.Current?["Status.ILSpyUnavailable"] ?? "本机没有找到 ILSpy");
        }
    }

}
