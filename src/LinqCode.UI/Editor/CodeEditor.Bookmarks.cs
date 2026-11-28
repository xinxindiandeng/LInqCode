using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;
using TextSearch = LinqCode.Core.Text.TextSearch;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    // ------------------------------------------------------------------ 书签
    // 参考实现有 22 条书签命令，其实只有五种行为：切换 / 设置编号 / 转到编号 / 下一处 / 上一处。
    // 编号差异交给参数，不重复写 18 个方法。

    /// <summary>切换光标行的书签。</summary>
    public void ToggleBookmark()
    {
        _bookmarks.Toggle(EditorBox.TextArea.Caret.Line);
        RefreshBookmarkMargin();
    }

    /// <summary>把编号书签 1–9 打到光标行。</summary>
    public void SetBookmark(int slot)
    {
        _bookmarks.Set(slot, EditorBox.TextArea.Caret.Line);
        RefreshBookmarkMargin();
    }

    /// <summary>跳到编号书签；没设置过就什么都不做。</summary>
    public void GoToBookmark(int slot)
    {
        if (_bookmarks.GetSlot(slot) is { } line)
        {
            GoToLine(line);
        }
    }

    public void GoToNextBookmark()
    {
        if (_bookmarks.Next(EditorBox.TextArea.Caret.Line) is { } line)
        {
            GoToLine(line);
        }
    }

    public void GoToPreviousBookmark()
    {
        if (_bookmarks.Previous(EditorBox.TextArea.Caret.Line) is { } line)
        {
            GoToLine(line);
        }
    }

    public void ClearBookmarks()
    {
        _bookmarks.Clear();
        RefreshBookmarkMargin();
    }

    private void OnBookmarkLineClicked(object? sender, int line)
    {
        EditorBox.TextArea.Caret.Line = line;
        ToggleBookmark();
    }

    private void RefreshBookmarkMargin() => _bookmarkMargin.SetLines(_bookmarks.Lines);

    /// <summary>
    /// 书签快捷键：Ctrl+F2 切换、Ctrl+Shift+F2 下一处、Ctrl+Alt+F2 上一处、
    /// Ctrl+Shift+1..9 设置编号、Ctrl+1..9 跳转。返回是否已消费该按键。
    /// </summary>
    private bool TryHandleBookmarkShortcut(KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.F2)
        {
            if (modifiers == ModifierKeys.Control)
            {
                ToggleBookmark();
                return true;
            }

            if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                GoToNextBookmark();
                return true;
            }

            if (modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
            {
                GoToPreviousBookmark();
                return true;
            }
        }

        var slot = e.Key is >= Key.D1 and <= Key.D9 ? (int)e.Key - (int)Key.D0 : 0;
        if (slot == 0)
        {
            return false;
        }

        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            SetBookmark(slot);
            return true;
        }

        if (modifiers == ModifierKeys.Control)
        {
            GoToBookmark(slot);
            return true;
        }

        return false;
    }

}
