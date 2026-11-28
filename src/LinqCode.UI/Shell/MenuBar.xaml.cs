using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Text;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

/// <summary>标题栏左侧的菜单栏；窗口只负责布局，菜单分发留在这里。</summary>
public partial class MenuBar : UserControl
{
    /// <summary>菜单动作表：纯同步的编辑器操作按 Tag 查表执行，新增动作只需加一行。</summary>
    private static readonly Dictionary<string, Action<Editor.CodeEditor>> SyncEditorActions = BuildEditorActions();

    private static Dictionary<string, Action<Editor.CodeEditor>> BuildEditorActions()
    {
        var actions = new Dictionary<string, Action<Editor.CodeEditor>>(StringComparer.Ordinal)
        {
            ["Undo"] = editor => editor.UndoEdit(),
            ["Redo"] = editor => editor.RedoEdit(),
            ["Cut"] = editor => editor.CutSelection(),
            ["Copy"] = editor => editor.CopySelection(),
            ["Paste"] = editor => editor.PasteFromClipboard(),
            ["SelectAll"] = editor => editor.SelectAllText(),
            ["Find"] = editor => editor.OpenFind(),
            ["Replace"] = editor => editor.OpenReplace(),
            ["FindNext"] = editor => editor.FindNextMatch(),
            ["FindPrevious"] = editor => editor.FindPreviousMatch(),
            ["ToggleComment"] = editor => editor.ToggleCommentSelection(),
            ["Comment"] = editor => editor.CommentSelection(),
            ["Uncomment"] = editor => editor.UncommentSelection(),
            ["DuplicateLine"] = editor => editor.DuplicateSelectedLines(),
            ["MoveLineUp"] = editor => editor.MoveSelectedLines(-1),
            ["MoveLineDown"] = editor => editor.MoveSelectedLines(1),
            ["ToggleBreakpoint"] = editor => editor.ToggleBreakpointAtCaret(),
            ["GoToMatchingBracket"] = editor => editor.GoToMatchingBracket(),
            ["GoToLine"] = editor => editor.PromptGoToLine(),
            ["NavigateBack"] = editor => editor.NavigateBack(),
            ["NavigateForward"] = editor => editor.NavigateForward(),
            ["ToggleBookmark"] = editor => editor.ToggleBookmark(),
            ["NextBookmark"] = editor => editor.GoToNextBookmark(),
            ["PreviousBookmark"] = editor => editor.GoToPreviousBookmark(),
            ["ClearBookmarks"] = editor => editor.ClearBookmarks(),
            ["AddNextOccurrence"] = editor => editor.AddNextOccurrence(),
            ["AddAllOccurrences"] = editor => editor.AddAllOccurrences(),
            ["MoveLastCursor"] = editor => editor.MoveLastCursorToNext(),
            ["RemoveLastCursor"] = editor => editor.RemoveLastCursor(),
            ["ToggleFold"] = editor => editor.ToggleFold(),
            ["FoldTopLevel"] = editor => editor.FoldTopLevel(),
            ["ToggleAllFolds"] = editor => editor.ToggleAllFolds(),
            ["FoldToDefinitions"] = editor => editor.FoldToDefinitions(),
            ["InsertSnippet"] = editor => editor.InsertSnippet(),
            ["SurroundWith"] = editor => editor.SurroundWithSnippet(),
            ["ManageSnippets"] = editor => editor.ManageSnippets(),
        };

        // 参考实现把「设置 1–9 / 转到 1–9」拆成 18 条命令，这里只是同一个方法换编号。
        for (var slot = 1; slot <= 9; slot++)
        {
            var captured = slot;
            actions[$"SetBookmark{slot}"] = editor => editor.SetBookmark(captured);
            actions[$"GoToBookmark{slot}"] = editor => editor.GoToBookmark(captured);
        }

        return actions;
    }

    public MenuBar() => InitializeComponent();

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

    /// <summary>视图菜单的「滚动结果」子菜单：Tag 就是 <see cref="ResultScrollAction"/> 的名字。</summary>
    private void OnResultsNestingClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        if (Window.GetWindow(this) is not MainWindow window
            || !int.TryParse(tag, System.Globalization.NumberStyles.Integer,
                             System.Globalization.CultureInfo.InvariantCulture, out var level))
        {
            return;
        }

        // WPF 的可勾选菜单项点击时会自己翻一次本地值：点「已经勾着的那一项」会先变成未勾，
        // 而层级没变、绑定不会重新推值，于是留下一个假空勾。这里显式补回来。
        if (sender is MenuItem item)
        {
            item.IsChecked = true;
        }

        window.SetResultsNestingLevel(level);
    }

    private void OnResultsScrollClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        if (Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        // FromEditor 是唯一的非枚举动作：按光标行定位到对应结果块（块来自哪个 Dump 调用行）。
        if (string.Equals(tag, "FromEditor", StringComparison.Ordinal))
        {
            window.ScrollResultsToEditorLine();
            return;
        }

        if (Enum.TryParse<ResultScrollAction>(tag, ignoreCase: false, out var action))
        {
            window.ScrollResults(action);
        }
    }

    private void OnAutoScrollResultsClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem item || Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        if (window.ActiveResultsView() is not { } view)
        {
            // 没有结果区时把勾去掉：留着勾会让人以为「开了但没生效」。
            item.IsChecked = false;
            return;
        }

        view.AutoScrollToEnd = item.IsChecked;
    }

    private void OnExportChartsClicked(object sender, System.Windows.RoutedEventArgs e) =>
        ExportCharts(LinqCode.Core.Charts.ChartExportFormat.Svg);

    private void OnExportChartsPngClicked(object sender, System.Windows.RoutedEventArgs e) =>
        ExportCharts(LinqCode.Core.Charts.ChartExportFormat.Png);

    /// <summary>导出菜单的公共收尾：取消与「本来就没图」都不弹错误，只有写盘失败才上报。</summary>
    private void ExportCharts(LinqCode.Core.Charts.ChartExportFormat format)
    {
        if (Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        var png = format == LinqCode.Core.Charts.ChartExportFormat.Png;
        try
        {
            var written = png ? window.ExportResultChartsPng() : window.ExportResultChartsSvg();
            if (written.Count == 0)
            {
                // 没有图表（或用户在对话框里取消）：什么都不做，也不弹错误——
                // 「结果里本来就没图」是正常状态。
                return;
            }

            var text = LocalizationHub.Current?.Format("Results.ExportedCharts", written.Count, written[0])
                ?? $"已导出 {written.Count} 张图表到 {written[0]}";
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.StatusText = text;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (DataContext as MainViewModel)?.ReportUiError(ex, png ? "ExportChartPng" : "ExportChartSvg");
        }
    }

    /// <summary>开/关第二显示器上的结果镜像窗口。</summary>
    private void OnUndockResultsClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window)
        {
            window.ToggleResultsFloating();
        }
    }

    /// <summary>导出当前结果区的整页 HTML；取消保存不提示，写盘失败才上报。</summary>
    private void OnExportResultsHtmlClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        try
        {
            var path = window.ExportResultsHtml();
            if (path is null)
            {
                return;
            }

            if (DataContext is MainViewModel viewModel)
            {
                viewModel.StatusText = LocalizationHub.Current?.Format("Results.HtmlExported", path)
                    ?? $"已导出结果到 {path}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (DataContext as MainViewModel)?.ReportUiError(ex, "ExportResultsHtml");
        }
    }

    /// <summary>复制结果为富文本（CF_HTML + 纯文本兜底）。</summary>
    private void OnCopyResultsRichTextClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window
            && window.CopyResultsRichText()
            && DataContext is MainViewModel viewModel)
        {
            viewModel.StatusText = LocalizationHub.Current?["Results.CopiedRichText"] ?? "已把结果复制为富文本";
        }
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

    private async void OnEditorActionClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string action } || ActiveEditor() is not { } editor)
        {
            return;
        }

        try
        {
            await InvokeEditorActionAsync(editor, action);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // async void 没有调用方能接住异常：兜底上报，避免一个菜单动作把整个进程带崩。
            (DataContext as MainViewModel)?.ReportUiError(ex, "EditorAction");
        }
    }

    private static async Task InvokeEditorActionAsync(Editor.CodeEditor editor, string action)
    {
        switch (action)
        {
            case "Format":
                await editor.FormatAsync();
                break;
            case "ShowCodeFix":
                await editor.ShowCodeFixesAsync();
                break;
            case "GoToDefinition":
                await editor.GoToDefinitionAsync();
                break;
            case "FindReferences":
                await editor.FindReferencesAsync();
                break;
            case "GoToMember":
                await editor.GoToMemberAsync();
                break;
            case "GoToNextMember":
                await editor.GoToNextMemberAsync();
                break;
            case "GoToPreviousMember":
                await editor.GoToPreviousMemberAsync();
                break;
            case "GoToNextError":
                await editor.GoToNextErrorAsync();
                break;
            case "GoToPreviousError":
                await editor.GoToPreviousErrorAsync();
                break;
            case "ExecuteSelection":
                // 选中文本在编辑器里，运行在视图模型里：这一步是两者唯一的接线处。
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel viewModel)
                {
                    await viewModel.RunSelectionAsync(editor.GetSelectedText());
                }

                break;
            case "BenchmarkSelected":
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel benchShell)
                {
                    var wrapped = BenchmarkCode.Wrap(editor.GetSelectedText());
                    benchShell.StatusText = wrapped.Length > 0 && editor.InsertTextAtCaret(wrapped)
                        ? LocalizationHub.Current?["Status.BenchmarkWrapped"] ?? "已把所选代码包进基准测试"
                        : LocalizationHub.Current?["Status.NothingSelected"] ?? "请先选中要基准的代码";
                }

                break;
            case "CopyMarkdown":
                // 语言标签跟着当前文档走：SQL 用 sql，其余 C# 形态用 csharp。
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel shell)
                {
                    var kind = shell.SelectedTab?.Document.Header.Kind ?? QueryKind.Statements;
                    shell.StatusText = editor.CopySelectionAsMarkdown(kind)
                        ? LocalizationHub.Current?["Status.CopiedMarkdown"] ?? "已把所选代码复制为 Markdown 代码块"
                        : LocalizationHub.Current?["Status.NothingSelected"] ?? "请先选中要复制的代码";
                }

                break;
            case "CopyFilePath":
                // 路径在标签上而不是编辑器里：未保存的查询没有路径，提示先保存。
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel pathShell)
                {
                    var path = pathShell.SelectedTab?.FilePath;
                    if (string.IsNullOrEmpty(path))
                    {
                        pathShell.StatusText = LocalizationHub.Current?["Status.NoFilePath"] ?? "请先保存查询再复制路径";
                        break;
                    }

                    System.Windows.Clipboard.SetText(path);
                    pathShell.StatusText = LocalizationHub.Current?["Status.CopiedFilePath"] ?? "已复制文件路径";
                }

                break;
            case "PasteEscaped":
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel pasteShell)
                {
                    pasteShell.StatusText = editor.PasteAsEscapedString()
                        ? LocalizationHub.Current?["Status.PastedEscaped"] ?? "已按转义字符串粘贴"
                        : LocalizationHub.Current?["Status.ClipboardEmpty"] ?? "剪贴板里没有文本";
                }

                break;
            default:
                if (SyncEditorActions.TryGetValue(action, out var apply))
                {
                    apply(editor);
                }

                break;
        }
    }

    /// <summary>跳到执行点：导航行在视图模型里，这里只转发一次。</summary>
    private void OnJumpToExecutionPointClicked(object sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.JumpToExecutionPointCommand.Execute(null);

    /// <summary>编辑器在窗口的标签页模板里，菜单栏只能经宿主窗口取当前实例。</summary>
    private Editor.CodeEditor? ActiveEditor() =>
        System.Windows.Window.GetWindow(this) as MainWindow is { } window ? window.FindActiveEditor() : null;
}
