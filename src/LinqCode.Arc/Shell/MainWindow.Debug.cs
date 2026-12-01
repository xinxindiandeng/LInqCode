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
    // ------------------------------------------------------------------ 调试

    private async void OnDebugStartClick(object? sender, RoutedEventArgs e) => await StartDebugAsync().ConfigureAwait(true);

    private void OnToggleBreakpointClick(object? sender, RoutedEventArgs e) => ToggleBreakpointAtCaret();

    private async Task StartDebugAsync()
    {
        if (_shell?.Documents.SelectedDocument is { } document)
        {
            await document.StartDebugAsync().ConfigureAwait(true);
        }
    }

    private void RunOrContinue()
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        if (document.Debug.IsActive)
        {
            if (document.Debug.CanContinue)
            {
                _ = document.Debug.ContinueAsync();
            }

            return;
        }

        document.RunCommand.Execute(null);
    }

    /// <summary>Shift+F5：调试中停调试，否则取消当前运行。</summary>
    private async Task StopDebugOrRunAsync()
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        if (document.Debug.IsActive)
        {
            await document.StopDebugAsync().ConfigureAwait(true);
            return;
        }

        document.CancelCommand.Execute(null);
    }

    private void ToggleBreakpointAtCaret()
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        var line = ActiveDocumentPane()?.CaretLine ?? 1;
        document.ToggleBreakpoint(line);
    }

    private void OnRunToCursorClick(object? sender, RoutedEventArgs e) => RunToCursor();

    private void OnRunToCursorNoBreakpointsClick(object? sender, RoutedEventArgs e) =>
        RunToCursor(ignoreBreakpoints: true);

    private void OnEnableAllBreakpointsClick(object? sender, RoutedEventArgs e) =>
        _shell?.Documents.SelectedDocument?.EnableAllBreakpoints();

    private void OnDisableAllBreakpointsClick(object? sender, RoutedEventArgs e) =>
        _shell?.Documents.SelectedDocument?.DisableAllBreakpoints();

    private void OnClearAllBreakpointsClick(object? sender, RoutedEventArgs e) =>
        _shell?.Documents.SelectedDocument?.ClearAllBreakpoints();

    private void OnSetNextStatementClick(object? sender, RoutedEventArgs e) => SetNextStatement();

    /// <summary>
    /// 设置下一语句：行号同样只在界面层拿得到（编辑器实例在这里）。
    /// <para>
    /// 与运行到光标的区别必须落在语义上：这里不移除任何断点、也不推进执行，
    /// 而是让会话层改写指令指针；因此未暂停时什么都不做（菜单项此时也是灰的）。
    /// </para>
    /// </summary>
    private void SetNextStatement()
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        var line = ActiveDocumentPane()?.CaretLine ?? 0;
        if (line < 1)
        {
            return;
        }

        _ = document.SetNextStatementAsync(line);
    }

    /// <summary>
    /// 运行到光标：光标行只在界面层能拿到（编辑器实例在这里），
    /// 启动/继续的决策留给文档层，界面只负责把行号递过去。
    /// </summary>
    private void RunToCursor(bool ignoreBreakpoints = false)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        var line = ActiveDocumentPane()?.CaretLine ?? 1;
        _ = document.RunToCursorAsync(line, ignoreBreakpoints);
    }

}
