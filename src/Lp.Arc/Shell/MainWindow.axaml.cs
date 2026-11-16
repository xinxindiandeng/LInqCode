using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Lp.Abstractions.Ai;
using Lp.Arc.Assets;
using Lp.Arc.Dialogs;
using Lp.Arc.Localization;
using Lp.Arc.Services.Documents;
using Lp.Arc.Services.Plugins;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace Lp.Arc.Shell;

/// <summary>
/// 主窗口：只负责窗口外壳（自绘标题栏、窗口按钮、主题切换、标签点击）与菜单接线。
/// </summary>
/// <remarks>
/// 这里是界面与系统打交道的唯一一处，全部用 Avalonia 的跨平台 API：
/// <list type="bullet">
/// <item>拖动窗口用 <c>BeginMoveDrag</c>，不碰 Win32 的 <c>SendMessage(WM_NCLBUTTONDOWN)</c>；</item>
/// <item>标题栏用 <c>ExtendClientArea*</c>，Windows / macOS / Linux 各自交给平台处理装饰与缩放；</item>
/// <item>没有 <c>System.Windows.*</c>、没有 <c>DllImport</c>、没有注册表。</item>
/// </list>
/// </remarks>
public partial class MainWindow : Window
{
    private ShellViewModel? _shell;
    private bool _closeConfirmed;
    private string? _lastFind;

    public MainWindow()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
        PropertyChanged += OnWindowPropertyChanged;
        Closing += OnClosing;
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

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
    }

    // ------------------------------------------------------------------ 标签

    /// <summary>
    /// 当前标签的输出面板（只有可见的那个 DocumentPane 里的才算）。
    /// </summary>
    /// <remarks>
    /// 每个文档都有一份常驻的输出面板，只切 <c>IsVisible</c>；验收脚本要看的是「眼前这一个」。
    /// </remarks>
    private OutputPane? ActiveOutputPane()
    {
        foreach (var pane in this.GetVisualDescendants().OfType<DocumentPane>())
        {
            if (!pane.IsVisible)
            {
                continue;
            }

            var output = pane.FindControl<OutputPane>("OutputPanel");
            if (output is not null)
            {
                return output;
            }
        }

        return null;
    }

    /// <summary>当前可见文档的编辑器面板；编辑 / 查找 / 转到行都作用在它身上。</summary>
    private DocumentPane? ActiveDocumentPane() =>
        this.GetVisualDescendants().OfType<DocumentPane>().FirstOrDefault(pane => pane.IsVisible);

    /// <summary>
    /// 当前标签的输出表格列数/行数。冒烟与截图脚本用它证明「动态列真的建出来了」——
    /// 一个空表格看起来和「列没建成」一模一样，只有数字不会骗人。
    /// </summary>
    internal (int Columns, int Rows) SelectedOutputGrid() =>
        ActiveOutputPane() is { } output ? (output.ColumnCount, output.RowCount) : (0, 0);

    /// <summary>当前标签的语法关系图画出了几个方框。0 说明图是空的（数据没进去或布局没跑）。</summary>
    internal int SelectedSyntaxGraphBoxes() => ActiveOutputPane()?.GraphBoxCount ?? 0;

    /// <summary>把当前标签的语法页切到「关系图」单栏（截图脚本用来拍清楚图本身）。</summary>
    internal void ShowSyntaxGraphOnly() => ActiveOutputPane()?.ShowSyntaxGraphOnly();

    /// <summary>语法关系图当前缩放倍数。</summary>
    internal double SelectedSyntaxGraphZoom() => ActiveOutputPane()?.SyntaxGraphZoom ?? 0;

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

        return container.TranslatePoint(
            new Point(container.Bounds.Width / 2, container.Bounds.Height / 2),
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

    // ------------------------------------------------------------------ 文件

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt))
        {
            if (e.Key == Key.I)
            {
                e.Handled = true;
                ShowInstructionAssistant();
                return;
            }

            if (e.Key == Key.A)
            {
                e.Handled = true;
                _shell?.ShowAiPanel();
                return;
            }
        }

        // 调试/运行键在隧道阶段处理：编辑器可能吃掉普通按键，但 F5/F9/F10/F11 必须全局生效。
        if (e.Key == Key.F5)
        {
            switch (e.KeyModifiers)
            {
                case KeyModifiers.Alt:
                    e.Handled = true;
                    _ = StartDebugAsync();
                    return;
                case KeyModifiers.Shift:
                    e.Handled = true;
                    _ = StopDebugOrRunAsync();
                    return;
                case KeyModifiers.None:
                    e.Handled = true;
                    RunOrContinue();
                    return;
            }
        }

        if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = (ActiveDocumentPane()?.GoToDefinitionAsync() ?? Task.CompletedTask);
            return;
        }

        if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = (ActiveDocumentPane()?.GoToRenameAsync() ?? Task.CompletedTask);
            return;
        }

        if (e.Key == Key.F9 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            ToggleBreakpointAtCaret();
            return;
        }

        if (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            if (_shell?.Documents.SelectedDocument is { Debug.CanStep: true } document)
            {
                _ = document.Debug.StepOverAsync();
            }

            return;
        }

        if (e.Key == Key.F11)
        {
            if (e.KeyModifiers == KeyModifiers.None
                && _shell?.Documents.SelectedDocument is { Debug.CanStep: true } into)
            {
                e.Handled = true;
                _ = into.Debug.StepIntoAsync();
                return;
            }

            if (e.KeyModifiers == KeyModifiers.Shift
                && _shell?.Documents.SelectedDocument is { Debug.CanStep: true } outOf)
            {
                e.Handled = true;
                _ = outOf.Debug.StepOutAsync();
                return;
            }
        }

        if (e.Key == Key.F3 && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            e.Handled = true;
            _ = FindNextAsync(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
            ActiveDocumentPane()?.MoveSelectedLines(e.Key == Key.Up ? -1 : 1);
            return;
        }

        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.O:
                e.Handled = true;
                _ = OpenViaDialogAsync();
                break;
            case Key.S:
                e.Handled = true;
                _ = SaveSelectedAsync(saveAs: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;
            case Key.F when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                e.Handled = true;
                _ = (ActiveDocumentPane()?.FormatDocumentAsync() ?? Task.CompletedTask);
                break;
            case Key.F:
                e.Handled = true;
                _ = PromptFindAsync(forward: true);
                break;
            case Key.I:
                e.Handled = true;
                _ = (ActiveDocumentPane()?.ShowQuickInfoAsync() ?? Task.CompletedTask);
                break;
            case Key.Space:
                e.Handled = true;
                ActiveDocumentPane()?.ShowCompletion();
                break;
            case Key.G:
                e.Handled = true;
                _ = GoToLineAsync();
                break;
            case Key.D:
                e.Handled = true;
                ActiveDocumentPane()?.DuplicateSelectedLines();
                break;
            case Key.Oem2:
                e.Handled = true;
                ActiveDocumentPane()?.ToggleComment();
                break;
            case Key.OemPlus:
                e.Handled = true;
                _shell?.IncreaseFontSizeCommand.Execute(null);
                break;
            case Key.OemMinus:
                e.Handled = true;
                _shell?.DecreaseFontSizeCommand.Execute(null);
                break;
            case Key.D0:
                e.Handled = true;
                _shell?.ResetFontSizeCommand.Execute(null);
                break;
        }
    }

    // ------------------------------------------------------------------ 编辑动作

    private void OnUndoClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Undo();

    private void OnRedoClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Redo();

    private void OnCutClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Cut();

    private void OnCopyClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Copy();

    private void OnPasteClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Paste();

    private void OnSelectAllClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.SelectAll();

    private void OnDuplicateLineClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.DuplicateSelectedLines();

    private void OnMoveLineUpClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.MoveSelectedLines(-1);

    private void OnMoveLineDownClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.MoveSelectedLines(1);

    private void OnToggleCommentClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleComment();

    private void OnCommentClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.CommentLines();

    private void OnUncommentClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.UncommentLines();

    private async void OnFindClick(object? sender, RoutedEventArgs e) =>
        await PromptFindAsync(forward: true).ConfigureAwait(true);

    private async void OnFindNextClick(object? sender, RoutedEventArgs e) =>
        await FindNextAsync(forward: true).ConfigureAwait(true);

    private async void OnFindPreviousClick(object? sender, RoutedEventArgs e) =>
        await FindNextAsync(forward: false).ConfigureAwait(true);

    private async void OnGoToLineClick(object? sender, RoutedEventArgs e) =>
        await GoToLineAsync().ConfigureAwait(true);

    private void OnFormatDocumentClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.FormatDocumentAsync() ?? Task.CompletedTask);

    private void OnGoToDefinitionClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToDefinitionAsync() ?? Task.CompletedTask);

    /// <summary>NuGet 管理器只改文件头；还原仍走运行前那一步。</summary>
    private async void OnNuGetManagerClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        if (document.PackageRestorer is not { } restorer)
        {
            await MessageDialog.ShowAsync(this, ArcLocalizationHub.Current?["Dialog.NuGet.NoRestorer"]
                ?? "当前组合根没有配置 NuGet 还原器。").ConfigureAwait(true);
            return;
        }

        var dialog = new NuGetManagerDialog(restorer, document);
        await dialog.ShowDialog(this).ConfigureAwait(true);
    }

    private async Task PromptFindAsync(bool forward)
    {
        if (ActiveDocumentPane() is not { } pane)
        {
            return;
        }

        var dialog = new InputDialog(
            ArcLocalizationHub.Current?["Dialog.Find.Title"] ?? "查找",
            ArcLocalizationHub.Current?["Dialog.Find.Prompt"] ?? "查找内容",
            _lastFind ?? string.Empty);
        var query = await dialog.ShowDialog<string?>(this).ConfigureAwait(true);
        if (string.IsNullOrEmpty(query))
        {
            return;
        }

        _lastFind = query;
        if (!pane.Find(query, forward))
        {
            ShowError(ArcLocalizationHub.Current?["Dialog.Find.NotFound"] ?? "未找到匹配项。");
        }
    }

    private async Task FindNextAsync(bool forward)
    {
        if (ActiveDocumentPane() is not { } pane)
        {
            return;
        }

        if (string.IsNullOrEmpty(_lastFind))
        {
            await PromptFindAsync(forward).ConfigureAwait(true);
            return;
        }

        if (!pane.Find(_lastFind, forward))
        {
            ShowError(ArcLocalizationHub.Current?["Dialog.Find.NotFound"] ?? "未找到匹配项。");
        }
    }

    private async Task GoToLineAsync()
    {
        if (ActiveDocumentPane() is not { } pane)
        {
            return;
        }

        var prompt = ArcLocalizationHub.Current?.Format("Dialog.GoToLine.Range", pane.LineCount)
            ?? $"行号（1–{pane.LineCount}）";
        var dialog = new InputDialog(
            ArcLocalizationHub.Current?["Dialog.GoToLine.Title"] ?? "转到行",
            prompt);
        var input = await dialog.ShowDialog<string?>(this).ConfigureAwait(true);
        if (input is null)
        {
            return;
        }

        if (!int.TryParse(input, out var line))
        {
            ShowError(ArcLocalizationHub.Current?["Dialog.GoToLine.Invalid"] ?? "请输入有效的行号。");
            return;
        }

        pane.GoToLine(line);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e) =>
        await OpenViaDialogAsync().ConfigureAwait(true);

    private async void OnSaveClick(object? sender, RoutedEventArgs e) =>
        await SaveSelectedAsync(saveAs: false).ConfigureAwait(true);

    private async void OnSaveAsClick(object? sender, RoutedEventArgs e) =>
        await SaveSelectedAsync(saveAs: true).ConfigureAwait(true);

    private async void OnSaveAllClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is null)
        {
            return;
        }

        foreach (var document in _shell.Documents.Documents.Where(candidate => candidate.IsDirty).ToArray())
        {
            if (!await SaveDocumentAsync(document, saveAs: false).ConfigureAwait(true))
            {
                break;
            }
        }
    }

    private async void OnCloseAllClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is not null)
        {
            await _shell.Documents.CloseAllAsync().ConfigureAwait(true);
        }
    }

    private async void OnCloseUnmodifiedClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is not null)
        {
            await _shell.Documents.CloseUnmodifiedAsync().ConfigureAwait(true);
        }
    }

    private async void OnRevertClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { FilePath: { } path } document)
        {
            return;
        }

        if (document.IsDirty)
        {
            var message = ArcLocalizationHub.Current?.Format("Dialog.Revert.Message", Path.GetFileName(path))
                ?? $"“{Path.GetFileName(path)}”有未保存的更改，重新加载会丢弃它们。继续吗？";
            var confirmed = await new ConfirmDialog(
                ArcLocalizationHub.Current?["Dialog.Revert.Title"] ?? "重新加载",
                message,
                ArcLocalizationHub.Current?["Dialog.Revert.Title"] ?? "重新加载")
                .ShowDialog<bool>(this)
                .ConfigureAwait(true);
            if (!confirmed)
            {
                return;
            }
        }

        try
        {
            _shell.Documents.RevertFile(document);
            RefreshRecentMenu();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
    }

    private async void OnRenameClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { FilePath: { } path } document)
        {
            return;
        }

        var dialog = new InputDialog(
            ArcLocalizationHub.Current?["Menu.File.Rename"] ?? "重命名",
            ArcLocalizationHub.Current?["Dialog.Rename.Prompt"] ?? "新的文件名",
            Path.GetFileName(path));
        var name = await dialog.ShowDialog<string?>(this).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            _shell.Documents.RenameFile(document, name);
            document.ReportStatus(ArcLocalizationHub.Current?.Format("Status.Renamed", Path.GetFileName(document.FilePath))
                ?? $"已重命名为 {Path.GetFileName(document.FilePath)}");
            RefreshRecentMenu();
            _shell.Explorer.Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowError(ex.Message);
        }
    }

    private void OnOpenContainingFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument?.FilePath is not { } path)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                using var process = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError(ex.Message);
        }
    }

    private async Task OpenViaDialogAsync()
    {
        var title = ArcLocalizationHub.Current?["Dialog.OpenQuery"] ?? "打开查询";
        var allFiles = ArcLocalizationHub.Current?["Dialog.Filter.AllFiles"] ?? "所有文件";
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType($"{title} (*.linq)") { Patterns = ["*.linq"] },
                new FilePickerFileType("C# (*.cs)") { Patterns = ["*.cs"] },
                new FilePickerFileType(allFiles) { Patterns = ["*"] },
            ],
        }).ConfigureAwait(true);

        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        OpenPath(path);
    }

    private void OpenPath(string path)
    {
        if (_shell is null)
        {
            return;
        }

        try
        {
            _shell.Documents.OpenFile(path);
            RefreshRecentMenu();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
    }

    private async Task<bool> SaveSelectedAsync(bool saveAs)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return false;
        }

        return await SaveDocumentAsync(document, saveAs).ConfigureAwait(true);
    }

    private async Task<bool> SaveDocumentAsync(ArcDocument document, bool saveAs)
    {
        if (_shell is null)
        {
            return false;
        }

        try
        {
            if (!saveAs && document.FilePath is { } existingPath)
            {
                _shell.Documents.SaveFileAs(document, existingPath);
                RefreshRecentMenu();
                return true;
            }

            var title = ArcLocalizationHub.Current?["Dialog.SaveQuery"] ?? "保存查询";
            var allFiles = ArcLocalizationHub.Current?["Dialog.Filter.AllFiles"] ?? "所有文件";
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = document.Title,
                DefaultExtension = "linq",
                FileTypeChoices =
                [
                    new FilePickerFileType($"{title} (*.linq)") { Patterns = ["*.linq"] },
                    new FilePickerFileType(allFiles) { Patterns = ["*"] },
                ],
            }).ConfigureAwait(true);

            if (file?.TryGetLocalPath() is not { } path)
            {
                return false;
            }

            _shell.Documents.SaveFileAs(document, path);
            RefreshRecentMenu();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    /// <summary>关闭脏文档时的确认；选择保存时复用同一条保存链路，失败就保持标签不关。</summary>
    private async Task<bool> ConfirmCloseAsync(ArcDocument document)
    {
        var localizer = ArcLocalizationHub.Current;
        var message = localizer?.Format("Dialog.UnsavedClose.SaveMessage", document.Title)
            ?? $"“{document.Title}”有未保存的更改。关闭前要保存吗？";
        var dialog = new UnsavedChangesDialog(message)
        {
            Title = localizer?["Dialog.UnsavedClose.Title"] ?? "未保存的更改",
        };

        if (!await dialog.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            return false;
        }

        return dialog.Choice switch
        {
            UnsavedChangesChoice.Save => await SaveDocumentAsync(document, saveAs: false).ConfigureAwait(true),
            UnsavedChangesChoice.Discard => true,
            _ => false,
        };
    }

    private void RefreshRecentMenu()
    {
        OpenRecentMenu.Items.Clear();
        var recent = _shell?.Documents.RecentFiles ?? [];
        if (recent.Count == 0)
        {
            OpenRecentMenu.Items.Add(new MenuItem
            {
                Header = ArcLocalizationHub.Current?["Menu.File.NoRecent"] ?? "（暂无最近文件）",
                IsEnabled = false,
            });
            return;
        }

        foreach (var path in recent)
        {
            var item = new MenuItem { Header = path };
            ToolTip.SetTip(item, path);
            item.Click += (_, _) => OpenPath(path);
            OpenRecentMenu.Items.Add(item);
        }
    }

    private void ShowError(string message)
    {
        var dialog = new Window
        {
            Title = "Lp",
            Width = 430,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (IBrush?)this.FindResource("WindowBackgroundBrush"),
            Foreground = (IBrush?)this.FindResource("ForegroundBrush"),
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(22, 18),
            },
        };
        dialog.ShowDialog(this);
    }

    // ------------------------------------------------------------------ 选项

    private void OnInstructionAssistantClick(object? sender, RoutedEventArgs e) => ShowInstructionAssistant();

    private void ShowInstructionAssistant()
    {
        if (_shell?.Instructions is not { } instructions)
        {
            return;
        }

        new InstructionAssistantWindow(instructions).ShowDialog(this);
    }

    private void OnAiAssistantClick(object? sender, RoutedEventArgs e) => _shell?.ShowAiPanel();

    private async Task ShowAiSettingsAsync()
    {
        if (_shell?.Ai is not { } ai)
        {
            return;
        }

        await new AiSettingsDialog(ai).ShowDialog(this).ConfigureAwait(true);
        if (_shell.ActiveAiPanel is { } panel)
        {
            await panel.RefreshConfiguredAsync().ConfigureAwait(true);
        }
    }

    private async Task<AiApprovalDecision?> RequestAiApprovalAsync(AiApprovalRequest request) =>
        await new AiApprovalDialog(request)
            .ShowDialog<AiApprovalDecision?>(this)
            .ConfigureAwait(true);

    private async void OnNewDatabaseClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            await shell.Database.CreateDatabaseAsync(this).ConfigureAwait(true);
        }
    }

    private async void OnOpenDatabaseClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            await shell.Database.OpenDatabaseAsync(this).ConfigureAwait(true);
        }
    }

    private async void OnNewTableClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            await shell.Database.CreateTableAsync(this).ConfigureAwait(true);
        }
    }

    private void OnManageConnectionsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        new ConnectionsDialog(connections, _shell.Schema).ShowDialog(this);
    }

    private async void OnAddConnectionClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        var dialog = new ConnectionDialog(connections);
        if (await dialog.ShowDialog<bool?>(this).ConfigureAwait(true) == true)
        {
            _shell.RefreshSchema();
        }
    }

    private async void OnEditConnectionClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        var connection = _shell.Documents.ActiveDocument?.Connection;
        if (connection is null)
        {
            ShowError(ArcLocalizationHub.Current?["Schema.NoConnectionSelected"]
                ?? "当前标签没有选择连接。请先在工具栏连接下拉里选一个，或使用「连接管理」。");
            return;
        }

        var dialog = new ConnectionDialog(connections, connection);
        if (await dialog.ShowDialog<bool?>(this).ConfigureAwait(true) == true)
        {
            _shell.RefreshSchema();
        }
    }

    private async void OnDeleteConnectionClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        var connection = _shell.Documents.ActiveDocument?.Connection;
        if (connection is null)
        {
            ShowError(ArcLocalizationHub.Current?["Schema.NoConnectionForDelete"]
                ?? "当前标签没有选择连接，无法删除。请使用「连接管理」选择要删除的连接。");
            return;
        }

        var localizer = ArcLocalizationHub.Current;
        var confirm = new ConfirmDialog(
            localizer?["Schema.DeleteConnection"] ?? "删除连接",
            localizer?.Format("Schema.DeleteConnectionNote", connection.Name)
                ?? $"删除连接“{connection.Name}”？密码引用也会一并移除。",
            localizer?["Schema.DeleteConnection"] ?? "删除");
        if (!await confirm.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            return;
        }

        await connections.DeleteAsync(connection).ConfigureAwait(true);
        foreach (var document in _shell.Documents.Documents)
        {
            if (ReferenceEquals(document.Connection, connection))
            {
                document.Connection = null;
            }
        }

        _shell.RefreshSchema();
    }

    private void OnRefreshSchemaClick(object? sender, RoutedEventArgs e) => _shell?.RefreshSchema();

    /// <summary>选项：语言 / 隔离 / 超时是启动期配置，保存后提示重启；结果面板显隐立即生效。</summary>
    private async void OnOptionsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Preferences is not { } preferences)
        {
            return;
        }

        var dialog = new OptionsDialog(preferences.Current);
        if (!await dialog.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            return;
        }

        var updated = dialog.Preferences;
        preferences.Save(updated);
        _shell.Settings.IsResultsVisible = updated.ShowResultsPanel;
    }

    private void OnShortcutsClick(object? sender, RoutedEventArgs e) =>
        new ShortcutsDialog().ShowDialog(this);

    private void OnAboutClick(object? sender, RoutedEventArgs e)
    {
        var text = new TextBlock
        {
            Text = ArcLocalizationHub.Current?["Dialog.About.Text"]
                ?? "基于项目文档、运行于 .NET 10 的 LINQPad 复刻。",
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
        if (sender is MenuItem { DataContext: ArcPluginCommand command } && _shell is { } shell)
        {
            await shell.RunPluginAsync(command, CancellationToken.None).ConfigureAwait(true);
        }
    }

    // ------------------------------------------------------------------ 主题

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArcShellSettings.IsDarkTheme) or null)
        {
            ApplyTheme();
        }
    }

    /// <summary>
    /// 应用明暗主题。Arc 负责控件外观，<c>RequestedThemeVariant</c> 负责让 Avalonia 自己的控件
    /// （以及 AvaloniaEdit 的默认前景色）跟着变——两者缺一，界面上就会有一半还留在旧主题里。
    /// </summary>
    private void ApplyTheme()
    {
        var dark = _shell?.Settings.IsDarkTheme == true;
        ArcTheme.Apply(theme => theme.Appearance(dark ? ArcAppearance.Dark : ArcAppearance.Light));
        RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
    }
}
