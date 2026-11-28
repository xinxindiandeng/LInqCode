using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    // ------------------------------------------------------------------ 书签
    // 与 WPF 端同一套语义（内核 Bookmarks），22 条参考命令收敛成五种行为。

    /// <summary>切换光标行的书签。</summary>
    public void ToggleBookmark()
    {
        _bookmarks.Toggle(CaretLine);
        RefreshBookmarkMargin();
    }

    /// <summary>把编号书签 1–9 打到光标行。</summary>
    public void SetBookmark(int slot)
    {
        _bookmarks.Set(slot, CaretLine);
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
        if (_bookmarks.Next(CaretLine) is { } line)
        {
            GoToLine(line);
        }
    }

    public void GoToPreviousBookmark()
    {
        if (_bookmarks.Previous(CaretLine) is { } line)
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

    /// <summary>先按当前行数收缩，再交给边栏；文本变短后越界书签不留幽灵标记。</summary>
    private void RefreshBookmarkMargin()
    {
        _bookmarks.Trim(LineCount);
        _bookmarkMargin.SetLines(_bookmarks.Lines);
    }

    /// <summary>
    /// 书签快捷键：Ctrl+F2 切换、Ctrl+Shift+F2 下一处、Ctrl+Alt+F2 上一处、
    /// Ctrl+Shift+1..9 设置编号、Ctrl+1..9 跳转。返回是否已消费该按键。
    /// </summary>
    private bool TryHandleBookmarkShortcut(KeyEventArgs e)
    {
        var modifiers = e.KeyModifiers;
        if (e.Key == Key.F2)
        {
            if (modifiers == KeyModifiers.Control)
            {
                ToggleBookmark();
                return true;
            }

            if (modifiers == (KeyModifiers.Control | KeyModifiers.Shift))
            {
                GoToNextBookmark();
                return true;
            }

            if (modifiers == (KeyModifiers.Control | KeyModifiers.Alt))
            {
                GoToPreviousBookmark();
                return true;
            }
        }

        var slot = e.Key is >= Key.D1 and <= Key.D9 ? (int)e.Key - (int)Key.D1 + 1 : 0;
        if (slot == 0)
        {
            return false;
        }

        if (modifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            SetBookmark(slot);
            return true;
        }

        if (modifiers == KeyModifiers.Control)
        {
            GoToBookmark(slot);
            return true;
        }

        return false;
    }

}
