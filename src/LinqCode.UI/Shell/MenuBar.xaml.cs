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
            ["Bracify"] = editor => editor.BracifySelection(),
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

    /// <summary>跳到执行点：导航行在视图模型里，这里只转发一次。</summary>
    private void OnJumpToExecutionPointClicked(object sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.JumpToExecutionPointCommand.Execute(null);

    private void OnEnableAllBreakpointsClick(object sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.EnableAllBreakpoints();

    private void OnDisableAllBreakpointsClick(object sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.DisableAllBreakpoints();

    private void OnClearAllBreakpointsClick(object sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.ClearAllBreakpoints();

    private void OnRunToCursorNoBreakpointsClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            _ = viewModel.RunToCursorNoBreakpointsAsync();
        }
    }

    /// <summary>编辑器在窗口的标签页模板里，菜单栏只能经宿主窗口取当前实例。</summary>
    private Editor.CodeEditor? ActiveEditor() =>
        System.Windows.Window.GetWindow(this) as MainWindow is { } window ? window.FindActiveEditor() : null;
}
