using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Lp.UI.Shell;

/// <summary>标题栏左侧的菜单栏；窗口只负责布局，菜单分发留在这里。</summary>
public partial class MenuBar : UserControl
{
    /// <summary>菜单动作表：纯同步的编辑器操作按 Tag 查表执行，新增动作只需加一行。</summary>
    private static readonly Dictionary<string, Action<Editor.CodeEditor>> SyncEditorActions = new(StringComparer.Ordinal)
    {
        ["Undo"] = editor => editor.UndoEdit(),
        ["Redo"] = editor => editor.RedoEdit(),
        ["Cut"] = editor => editor.CutSelection(),
        ["Copy"] = editor => editor.CopySelection(),
        ["Paste"] = editor => editor.PasteFromClipboard(),
        ["SelectAll"] = editor => editor.SelectAllText(),
        ["Find"] = editor => editor.OpenFind(),
        ["FindNext"] = editor => editor.FindNextMatch(),
        ["FindPrevious"] = editor => editor.FindPreviousMatch(),
        ["ToggleComment"] = editor => editor.ToggleCommentSelection(),
        ["Comment"] = editor => editor.CommentSelection(),
        ["Uncomment"] = editor => editor.UncommentSelection(),
        ["DuplicateLine"] = editor => editor.DuplicateSelectedLines(),
        ["MoveLineUp"] = editor => editor.MoveSelectedLines(-1),
        ["MoveLineDown"] = editor => editor.MoveSelectedLines(1),
        ["ToggleBreakpoint"] = editor => editor.ToggleBreakpointAtCaret(),
        ["GoToLine"] = editor => editor.PromptGoToLine(),
    };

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
            case "GoToDefinition":
                await editor.GoToDefinitionAsync();
                break;
            default:
                if (SyncEditorActions.TryGetValue(action, out var apply))
                {
                    apply(editor);
                }

                break;
        }
    }

    /// <summary>编辑器在窗口的标签页模板里，菜单栏只能经宿主窗口取当前实例。</summary>
    private Editor.CodeEditor? ActiveEditor() =>
        System.Windows.Window.GetWindow(this) as MainWindow is { } window ? window.FindActiveEditor() : null;
}
