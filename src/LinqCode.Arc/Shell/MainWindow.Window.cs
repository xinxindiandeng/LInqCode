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
using LinqCode.Abstractions.Ai;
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
    /// <summary>关窗前逐个确认脏文档：取消就中止关闭，避免点窗口 X 丢代码。</summary>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || _shell is null)
        {
            return;
        }

        var dirty = _shell.Documents.Documents.Where(document => document.IsDirty).ToArray();
        if (dirty.Length == 0)
        {
            return;
        }

        e.Cancel = true;
        foreach (var document in dirty)
        {
            if (!await ConfirmCloseAsync(document).ConfigureAwait(true))
            {
                return;
            }
        }

        _closeConfirmed = true;
        Close();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_shell is not null)
        {
            _shell.Settings.PropertyChanged -= OnSettingsChanged;
            _shell.Plugins.Commands.CollectionChanged -= OnPluginCommandsChanged;
            ArcExceptionLog.Recorded -= OnUnhandledExceptionRecorded;
            _shell.Documents.ConfirmClose = null;
            _shell.AiConfigurator = null;
            if (_shell.Ai?.Approval is { } previousApproval)
            {
                previousApproval.Handler = null;
            }
        }

        _shell = DataContext as ShellViewModel;
        if (_shell is null)
        {
            return;
        }

        _shell.Settings.PropertyChanged += OnSettingsChanged;
        _shell.Plugins.Commands.CollectionChanged += OnPluginCommandsChanged;
        _shell.Documents.ConfirmClose = ConfirmCloseAsync;
        _shell.AiConfigurator = _ => ShowAiSettingsAsync();

        // 未处理异常落盘之外再给一行回执：WinExe 没有控制台，只有日志的话
        // 用户看到的是「点了没反应」，日志里的栈只有开发者会去翻。
        ArcExceptionLog.Recorded -= OnUnhandledExceptionRecorded;
        ArcExceptionLog.Recorded += OnUnhandledExceptionRecorded;

        if (_shell.Ai?.Approval is { } approval)
        {
            approval.Handler = async (request, cancellationToken) =>
            {
                var decision = await Dispatcher.UIThread
                    .InvokeAsync(() => RequestAiApprovalAsync(request))
                    .ConfigureAwait(true);
                return decision ?? AiApprovalDecision.Denied;
            };
        }

        ApplyTheme();
        RefreshPluginMenu();
        RefreshRecentMenu();
    }

    /// <summary>未处理异常 → 状态栏一行回执（详细栈仍在日志与诊断面板里）。</summary>
    private void OnUnhandledExceptionRecorded(ArcExceptionRecord record)
    {
        // 来源可能是任务调度器或后台线程：写绑定属性一律回界面线程。
        Dispatcher.UIThread.Post(() =>
        {
            var message = ArcLocalizationHub.Current?.Format("Status.UnhandledError", record.Message)
                ?? $"上一步操作失败：{record.Message}";
            _shell?.Documents.SelectedDocument?.ShowStatusHint(message);
        });
    }

    // ------------------------------------------------------------------ 标题栏

    /// <summary>
    /// 标题栏拖动。点在菜单、输入框、按钮上时不拖：那些控件要自己处理指针。
    /// </summary>
    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (IsInteractiveSource(e.Source))
        {
            return;
        }

        BeginMoveDrag(e);
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsInteractiveSource(e.Source))
        {
            return;
        }

        ToggleMaximize();
    }

    private static bool IsInteractiveSource(object? source)
    {
        for (var current = source as Visual; current is not null; current = current.GetVisualParent())
        {
            if (current is MenuItem or Menu or Button or ToggleButton or TextBox or ComboBox)
            {
                return true;
            }
        }

        return false;
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != WindowStateProperty)
        {
            return;
        }

        // 最大化后按钮要变成「还原」字形，否则用户会以为再点一次还是最大化。
        // 直接取 Icons 里的几何：Arc 的资源字典里没有 Icon.* 键，
        // 之前 FindResource 找不到就抛 KeyNotFoundException —— 点放大按钮整窗崩溃。
        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Data = maximized ? Icons.Restore : Icons.Maximize;

        // 最小化 = 藏进托盘：窗口从任务栏消失，托盘图标保留，点托盘恢复。
        if (WindowState == WindowState.Minimized)
        {
            Hide();
        }
    }

}
