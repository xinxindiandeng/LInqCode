using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Lp.Abstractions.Schema;
using Lp.UI.Editor;
using Lp.UI.Localization;
using Lp.UI.Schema;
using Lp.UI.Themes;

namespace Lp.UI.Shell;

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

        viewModel.SchemaRefreshRequested += (_, _) => SchemaView.Refresh();
        SchemaView.CommandRequested += OnSchemaCommandRequested;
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

    /// <summary>视图模型收尾之后、窗口销毁之前的异步释放钩子，由宿主组合根接管（Lp.UI 不引用 Lp.App）。</summary>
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
