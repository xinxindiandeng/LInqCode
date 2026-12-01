using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    /// <summary>弹出“转到行”输入框；复用重命名对话框的输入框，避免为一次输入再写窗口。</summary>
    public void PromptGoToLine()
    {
        var localizer = LocalizationHub.Current;
        var dialog = new RenameDialog(
            CaretLine.ToString(),
            localizer?["Menu.Navigate.GoToLine"] ?? "Go to line",
            localizer?["Dialog.GoToLine.Prompt"] ?? "Line number:")
        {
            Owner = Window.GetWindow(this),
        };

        if (dialog.ShowDialog() == true && int.TryParse(dialog.NewName, out var line))
        {
            GoToLine(line);
        }
    }

    /// <summary>菜单里展示的编辑快捷键：编辑器有焦点时才生效，避免抢走其他控件的按键。</summary>
    private static bool MenuShortcutMatches(KeyEventArgs e) => e.Key switch
    {
        Key.G or Key.OemQuestion or Key.Divide => Keyboard.Modifiers == ModifierKeys.Control,
        Key.D => Keyboard.Modifiers is ModifierKeys.Control or ModifierKeys.Alt
            or (ModifierKeys.Alt | ModifierKeys.Shift),
        Key.L => Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift),
        Key.U => Keyboard.Modifiers == ModifierKeys.Control,
        Key.B => Keyboard.Modifiers == ModifierKeys.Control,
        Key.Up or Key.Down => Keyboard.Modifiers == ModifierKeys.Alt,
        _ => false,
    };

    private void ApplyMenuShortcut(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.G when Keyboard.Modifiers == ModifierKeys.Control:
                PromptGoToLine();
                break;
            case Key.OemQuestion or Key.Divide when Keyboard.Modifiers == ModifierKeys.Control:
                ToggleCommentSelection();
                break;
            case Key.D when Keyboard.Modifiers == ModifierKeys.Control:
                DuplicateSelectedLines();
                break;
            case Key.D when Keyboard.Modifiers == ModifierKeys.Alt:
                AddNextOccurrence();
                break;
            case Key.D when Keyboard.Modifiers == (ModifierKeys.Alt | ModifierKeys.Shift):
                MoveLastCursorToNext();
                break;
            case Key.L when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                AddAllOccurrences();
                break;
            case Key.U when Keyboard.Modifiers == ModifierKeys.Control:
                RemoveLastCursor();
                break;
            case Key.B when Keyboard.Modifiers == ModifierKeys.Control:
                BracifySelection();
                break;
            case Key.Up when Keyboard.Modifiers == ModifierKeys.Alt:
                MoveSelectedLines(-1);
                break;
            case Key.Down when Keyboard.Modifiers == ModifierKeys.Alt:
                MoveSelectedLines(1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void ApplyOperation(TextOperationResult result)
    {
        var document = EditorBox.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            if (!string.Equals(document.Text, result.Text, StringComparison.Ordinal))
            {
                document.Text = result.Text;
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.Select(
            Math.Clamp(result.SelectionStart, 0, document.TextLength),
            Math.Clamp(result.SelectionLength, 0, document.TextLength));
        EditorBox.Focus();
    }

    /// <summary>把光标与视口移到指定行（1 基），用于调用栈/断点跳转。</summary>
    public void GoToLine(int line)
    {
        var document = EditorBox.Document;
        if (line < 1 || line > document.LineCount)
        {
            return;
        }

        _navigation.Push(EditorBox.CaretOffset);

        var textLine = document.GetLineByNumber(line);
        EditorBox.Select(textLine.Offset, 0);
        EditorBox.ScrollToLine(line);
        var current = EditorBox.VerticalOffset;
        EditorBox.ScrollToVerticalOffset(Math.Max(0, current - (EditorBox.ViewportHeight / 3)));
        EditorBox.TextArea.Caret.BringCaretToView();
        EditorBox.Focus();
    }

}
