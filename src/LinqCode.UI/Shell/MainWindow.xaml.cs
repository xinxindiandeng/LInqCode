using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Editor;
using LinqCode.UI.Localization;
using LinqCode.UI.Schema;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        foreach (var binding in viewModel.Commands.CreateKeyBindings())
        {
            InputBindings.Add(binding);
        }

        // Shift+Alt+R：与 LINQPad 的「反射到 ILSpy」同键位；入口命令本身在无 ILSpy 时只提示。
        InputBindings.Add(new KeyBinding(
            viewModel.ReflectInILSpyCommand,
            new KeyGesture(Key.R, ModifierKeys.Shift | ModifierKeys.Alt)));

        viewModel.SchemaRefreshRequested += (_, _) => SchemaView.Refresh();
        SchemaView.CommandRequested += OnSchemaCommandRequested;
        ExplorerTree.ContextMenu = CreateExplorerContextMenu();
        ThemeManager.ApplyToWindow(this);

        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(640, workArea.Width - 24));
        Height = Math.Min(Height, Math.Max(480, workArea.Height - 24));
    }

    private void OnGlobalSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                viewModel.ShowCommandPalette(GlobalSearch.Text.Trim());
                e.Handled = true;
                break;
            case Key.Escape:
                GlobalSearch.Text = string.Empty;
                e.Handled = true;
                break;
        }
    }

    private void OnClearGlobalSearchClick(object sender, RoutedEventArgs e)
    {
        GlobalSearch.Text = string.Empty;
        GlobalSearch.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Q && Keyboard.Modifiers == ModifierKeys.Control)
        {
            GlobalSearch.Focus();
            GlobalSearch.SelectAll();
            e.Handled = true;
            return;
        }

        // Ctrl+F 在编辑器外也要能唤出查找条；焦点在全局搜索框时不抢。
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control &&
            !ReferenceEquals(Keyboard.FocusedElement, GlobalSearch) &&
            FindActiveEditor() is { } editor)
        {
            editor.OpenFind();
            e.Handled = true;
            return;
        }

        // Ctrl+H：同一根查找条，额外展开替换行。
        if (e.Key == Key.H && Keyboard.Modifiers == ModifierKeys.Control &&
            !ReferenceEquals(Keyboard.FocusedElement, GlobalSearch) &&
            FindActiveEditor() is { } replaceEditor)
        {
            replaceEditor.OpenReplace();
            e.Handled = true;
            return;
        }

        // F3 / Shift+F3：查找条没开也能直接续找上一次的词（与 Arc 同口径）。
        if (e.Key == Key.F3 &&
            (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift) &&
            FindActiveEditor() is { } searchEditor)
        {
            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                searchEditor.FindPreviousMatch();
            }
            else
            {
                searchEditor.FindNextMatch();
            }

            e.Handled = true;
            return;
        }

        // F4：引用和属性（参考实现的加速键；Ctrl+F 才是查找）。
        if (e.Key == Key.F4 && Keyboard.Modifiers == ModifierKeys.None && DataContext is MainViewModel shell)
        {
            if (shell.ReferencesCommand.CanExecute(null))
            {
                shell.ReferencesCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        // Alt+←/→：编辑器内的位置历史（转到定义、转到行都记过一笔）。
        if (e.Key is Key.Left or Key.Right &&
            Keyboard.Modifiers == ModifierKeys.Alt &&
            FindActiveEditor() is { } navigationEditor)
        {
            var moved = e.Key == Key.Left
                ? navigationEditor.NavigateBack()
                : navigationEditor.NavigateForward();
            if (moved)
            {
                e.Handled = true;
                return;
            }
        }

        // Ctrl+Shift+Enter：只跑选中的那段代码。
        if (e.Key == Key.Enter &&
            Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
            DataContext is MainViewModel selectionViewModel &&
            FindActiveEditor() is { } selectionEditor)
        {
            var selection = selectionEditor.GetSelectedText();
            if (!string.IsNullOrWhiteSpace(selection))
            {
                _ = selectionViewModel.RunSelectionAsync(selection);
                e.Handled = true;
                return;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnShowGridClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { SelectedTab: { } tab })
        {
            tab.ResultsPanelEnabled = true;
        }

        FindDescendant<Results.ResultsView>(DocumentTabs)?.ShowResults();
    }

    /// <summary>当前文档的结果区；分屏时返回主（左/上）那一份。</summary>
    internal Results.ResultsView? ActiveResultsView() => FindDescendant<Results.ResultsView>(DocumentTabs);

    /// <summary>把一条滚动命令交给当前结果区（视图菜单「滚动结果」子菜单的唯一入口）。</summary>
    internal void ScrollResults(LinqCode.Core.Results.ResultScrollAction action) =>
        ActiveResultsView()?.ScrollResults(action);

    /// <summary>滚到编辑器光标行对应的结果块（「从编辑器滚动结果」）。</summary>
    internal void ScrollResultsToEditorLine()
    {
        if (FindActiveEditor() is not { } editor)
        {
            return;
        }

        ActiveResultsView()?.ScrollToSourceLine(editor.CaretLine);
    }

    /// <summary>
    /// 改当前标签的结果折叠层级（视图菜单「折叠结果嵌套层级」的唯一入口）。
    /// </summary>
    /// <remarks>
    /// 写视图模型而不是直接写 <see cref="Results.ResultsView.NestingLevel"/>：菜单勾选态绑的是
    /// <c>SelectedTab.ResultsNestingLevel</c>，只改依赖属性会绕开它，界面和真实状态立刻分叉。
    /// </remarks>
    internal void SetResultsNestingLevel(int level)
    {
        if (DataContext is MainViewModel { SelectedTab: { } tab })
        {
            tab.ResultsNestingLevel = LinqCode.Core.Results.ResultNesting.Clamp(level);
        }
    }

    /// <summary>
    /// 导出当前结果里的图表 SVG。没有图表时返回空列表，由调用方决定是否提示。
    /// </summary>
    /// <remarks>
    /// 保存对话框放这里而不是 <see cref="Results.ResultsView"/>：那个控件是纯展示，
    /// 不让它依赖 <c>Microsoft.Win32</c>，单元测试里才好直接 new 出来。
    /// </remarks>
    internal IReadOnlyList<string> ExportResultChartsSvg() => ExportResultCharts(LinqCode.Core.Charts.ChartExportFormat.Svg);

    internal IReadOnlyList<string> ExportResultChartsPng() => ExportResultCharts(LinqCode.Core.Charts.ChartExportFormat.Png);

    /// <summary>保存框 + 导出。两种格式只差「标题/过滤器/默认扩展名」，对话框逻辑只写一遍。</summary>
    private IReadOnlyList<string> ExportResultCharts(LinqCode.Core.Charts.ChartExportFormat format)
    {
        var view = ActiveResultsView();
        var charts = view?.ChartsInResults() ?? [];
        if (view is null || charts.Count == 0)
        {
            return [];
        }

        var png = format == LinqCode.Core.Charts.ChartExportFormat.Png;
        var extension = LinqCode.Core.Charts.ChartExport.ExtensionOf(format);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = (png
                    ? LocalizationHub.Current?["Results.ExportChartPng"]
                    : LocalizationHub.Current?["Results.ExportChartSvg"])
                ?? (png ? "导出图表 PNG" : "导出图表 SVG"),
            Filter = (png
                    ? LocalizationHub.Current?["Results.FileTypePng"]
                    : LocalizationHub.Current?["Results.FileTypeSvg"])
                ?? (png ? "PNG 图片|*.png" : "SVG 文件|*.svg"),
            DefaultExt = "." + extension,
            AddExtension = true,
            FileName = LinqCode.Core.Charts.ChartExport.SuggestFileName(
                charts[0],
                DateTimeOffset.Now,
                1,
                charts.Count,
                extension),
        };

        return dialog.ShowDialog(this) == true
            ? view.ExportCharts(dialog.FileName, format)
            : [];
    }

    /// <summary>
    /// 把当前结果区导出成一份独立 HTML 文件；取消或没有结果区时返回 null。
    /// </summary>
    /// <remarks>
    /// 内容直接取 WebView 正在显示的那份文档，不另写一套排版：另写就会导出「一份看起来像、
    /// 但图表和折叠层级对不上」的样张。
    /// </remarks>
    internal string? ExportResultsHtml()
    {
        if (ActiveResultsView() is not { } view)
        {
            return null;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = LocalizationHub.Current?["Results.ExportHtml"] ?? "导出结果 HTML…",
            Filter = LocalizationHub.Current?["Results.FileTypeHtml"] ?? "HTML 文件|*.html|所有文件|*.*",
            DefaultExt = ".html",
            AddExtension = true,
            FileName = "results.html",
        };

        if (dialog.ShowDialog(this) != true)
        {
            return null;
        }

        // 不写 BOM：文档头已声明 utf-8，带 BOM 时部分查看器会在页首多出一个方块。
        File.WriteAllText(dialog.FileName, view.BuildCurrentHtml(), new UTF8Encoding(false));
        return dialog.FileName;
    }

    /// <summary>把当前结果复制成富文本（HTML + 纯文本兜底）；没有结果区时返回 false。</summary>
    internal bool CopyResultsRichText()
    {
        if (ActiveResultsView() is not { } view)
        {
            return false;
        }

        view.CopyHtmlToClipboard();
        return true;
    }

    private Results.ResultsFloatingWindow? _floatingResults;

    /// <summary>视图菜单「取消停靠到第二显示器」：开/关结果区镜像窗口，再点一次收回。</summary>
    internal void ToggleResultsFloating()
    {
        if (_floatingResults is not null)
        {
            _floatingResults.Close();
            return;
        }

        if (DataContext is not MainViewModel { SelectedTab: { } tab })
        {
            return;
        }

        _floatingResults = new Results.ResultsFloatingWindow(tab) { Owner = this };
        _floatingResults.Closed += (_, _) => _floatingResults = null;
        _floatingResults.Show();
    }

    private void OnClearConnectionClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SelectedConnection = null;
        }
    }

    private void OnAssistantsMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        menu.ItemsSource = viewModel.ToolMenuItems;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnConnectionMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        ConnectionMenuPopup.PlacementTarget = button;
        ConnectionMenuPopup.IsOpen = !ConnectionMenuPopup.IsOpen;
    }

    private void OnConnectionMenuActionClick(object sender, RoutedEventArgs e) =>
        ConnectionMenuPopup.IsOpen = false;

    private void OnTitleBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || IsInteractive(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            OnMaximizeClick(sender, e);
            return;
        }

        DragMove();
    }

    private static bool IsInteractive(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or TextBox or ComboBox or MenuItem)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (MaximizeButton is null)
        {
            return;
        }

        var maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized
            ? LocalizationHub.Current?["Window.Restore"] ?? "Restore"
            : LocalizationHub.Current?["Window.Maximize"] ?? "Maximize";
    }

    private void OnSchemaNodeActivated(object? sender, SchemaNode node)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ActivateSchemaNode(node);
        }
    }

    private async void OnSchemaCommandRequested(object? sender, SchemaCommandRequestedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        try
        {
            await viewModel.ExecuteSchemaCommandAsync(e.Command, e.Node);
        }
        catch (Exception)
        {
            // 对话框/驱动异常已在协调器里落到状态栏；这里兜住异步事件，避免 Dispatcher 未处理。
        }
    }

    private void OnExplorerDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ExplorerTree.SelectedItem is ExplorerNode { Path: { } path } &&
            DataContext is MainViewModel viewModel)
        {
            viewModel.OpenFile(path);
        }
    }

    /// <summary>示例/脚本树的右键菜单：打开并运行。菜单项在代码里建，见 <see cref="OnExplorerContextMenuOpening"/>。</summary>
    private ContextMenu CreateExplorerContextMenu()
    {
        var openAndRun = new MenuItem
        {
            Header = LocalizationHub.Current?["Explorer.OpenAndRun"] ?? "打开并运行",
        };
        openAndRun.Click += OnExplorerOpenAndRunClick;

        return new ContextMenu
        {
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 12,
            Items = { openAndRun },
        };
    }

    /// <summary>右键先选中被点的节点；文件夹与空节点不弹菜单（它们没有可运行的脚本体）。</summary>
    private void OnExplorerContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(ExplorerTree, source) is not TreeViewItem container ||
            container.DataContext is not ExplorerNode { IsFolder: false, Path: not null })
        {
            e.Handled = true;
            return;
        }

        container.IsSelected = true;
    }

    private void OnExplorerOpenAndRunClick(object sender, RoutedEventArgs e)
    {
        if (ExplorerTree.SelectedItem is ExplorerNode { Path: { } path } &&
            DataContext is MainViewModel viewModel)
        {
            viewModel.OpenAndRun(path);
        }
    }

    private void OnCaretPositionChanged(object? sender, CaretPosition position)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.UpdateCaret(position);
        }
    }

    private void OnSyntaxSpanSelected(object? sender, Results.SyntaxSpanSelection selection)
    {
        var editor = FindActiveEditor();
        if (editor is null)
        {
            return;
        }

        if (selection.IsEmpty)
        {
            editor.ClearSpanHighlight();
            return;
        }

        editor.HighlightSpan(selection.Start, selection.Length);
    }

    /// <summary>
    /// 图表下钻：把点中的数据点带到编辑器（分类 → 字符串字面量；Ctrl+点击 → 数值）。
    /// </summary>
    /// <remarks>
    /// 结果页只回传「点中了哪个点」，插到哪儿由这里决定 —— 必须是当前页签的编辑器。
    /// 分屏时两个 <see cref="Results.ResultsView"/> 都会发这个事件，写法一样。
    /// 状态栏写一句与悬浮提示同源的描述，用来证明带走的正是鼠标指着的那个点。
    /// </remarks>
    private void OnChartDrillDownRequested(object? sender, Results.ChartDrillDownRequest request)
    {
        if (FindActiveEditor() is not { } editor || !editor.InsertTextAtCaret(request.Text))
        {
            return;
        }

        if (DataContext is MainViewModel viewModel)
        {
            viewModel.StatusText = LocalizationHub.Current?.Format("Chart.DrillDown", request.Description)
                ?? $"Inserted {request.Description} into the editor";
        }
    }

    private async void OnAiPromptRequested(object? sender, string prompt)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        try
        {
            await viewModel.OpenAiAssistantAsync(string.IsNullOrWhiteSpace(prompt) ? null : prompt);
        }
        catch (Exception)
        {
            // command 路径同一入口；这里兜住异步事件里的异常，避免落到 Dispatcher 未处理。
        }
    }

    /// <summary>
    /// 编辑器在 TabControl 的 ContentTemplate 里（每个页签各自一份），拿不到字段引用，
    /// 只能从当前选中页签的可视树里找——未选中的页签内容不参与布局，树里只有一份，不会找错。
    /// </summary>
    internal Editor.CodeEditor? FindActiveEditor() => FindDescendant<Editor.CodeEditor>(DocumentTabs);

    private static T? FindDescendant<T>(DependencyObject? root)
        where T : DependencyObject
    {
        if (root is null)
        {
            return null;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private bool _shutdownStarted;
    private bool _shutdownCompleted;

    /// <summary>视图模型收尾之后、窗口销毁之前的异步释放钩子，由宿主组合根接管（LinqCode.UI 不引用 LinqCode.App）。</summary>
    public Func<Task>? BeforeCloseAsync { get; set; }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_shutdownCompleted)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (_shutdownStarted)
        {
            // 关闭流程已在进行：再次点击关闭只忽略，避免并发执行 ShutdownAsync 和重复 Close。
            return;
        }

        _shutdownStarted = true;
        if (DataContext is MainViewModel viewModel)
        {
            try
            {
                await viewModel.ShutdownAsync();
            }
            catch (Exception)
            {
                // 关闭流程不能因为恢复快照/调试会话失败而卡住窗口。
            }
        }

        if (BeforeCloseAsync is { } beforeClose)
        {
            try
            {
                await beforeClose();
            }
            catch (Exception)
            {
                // 释放失败不阻止退出；进程结束会回收剩余资源。
            }
        }

        // 当前 OnClosing 还没返回时直接 Close 会触发 VerifyNotClosing，排到下一轮 Dispatcher 再关。
        _ = Dispatcher.InvokeAsync(() =>
        {
            _shutdownCompleted = true;
            Close();
        });
    }
}
