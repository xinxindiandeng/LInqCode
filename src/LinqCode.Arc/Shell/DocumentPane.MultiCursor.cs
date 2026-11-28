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
using LinqCode.Core.Text;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    // ------------------------------------------------------------------ 多光标
    // 与 WPF 端共用内核 MultiSelection；这里只负责选区换算、着色和按键分发。

    /// <summary>把下一处相同文本加入多选区；没有选区时先扩成光标处的单词。</summary>
    public void AddNextOccurrence()
    {
        if (EnsureMultiStarted())
        {
            _multi.AddNext(EditorBox.Text);
        }

        RefreshMultiHighlights();
    }

    /// <summary>把所有相同文本一次性加入多选区。</summary>
    public void AddAllOccurrences()
    {
        if (EnsureMultiStarted())
        {
            _multi.AddAll(EditorBox.Text);
        }

        RefreshMultiHighlights();
    }

    /// <summary>撤掉最后一处，再从剩下的最后一处往后找下一处。</summary>
    public void MoveLastCursorToNext()
    {
        if (_multi.RemoveLast())
        {
            _multi.AddNext(EditorBox.Text);
        }

        RefreshMultiHighlights();
    }

    /// <summary>撤掉最后加入的一处。</summary>
    public void RemoveLastCursor()
    {
        _multi.RemoveLast();
        RefreshMultiHighlights();
    }

    private bool EnsureMultiStarted()
    {
        if (_multi.Ranges.Count > 0)
        {
            return true;
        }

        if (!_multi.Begin(CaretWordRange()))
        {
            return false;
        }

        var primary = _multi.Ranges[0];
        EditorBox.Select(primary.Offset, primary.Length);
        return true;
    }

    private TextMatch CaretWordRange()
    {
        if (EditorBox.SelectionLength > 0)
        {
            return new TextMatch(EditorBox.SelectionStart, EditorBox.SelectionLength);
        }

        var text = EditorBox.Text;
        var caret = Math.Clamp(EditorBox.CaretOffset, 0, text.Length);
        var start = caret;
        var end = caret;
        while (start > 0 && IsWordChar(text[start - 1]))
        {
            start--;
        }

        while (end < text.Length && IsWordChar(text[end]))
        {
            end++;
        }

        return new TextMatch(start, end - start);
    }

    private static bool IsWordChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    /// <summary>多选区激活时接管输入：把同一个字符插到每一处。</summary>
    private void OnMultiTextEntering(object? sender, TextInputEventArgs e)
    {
        if (!_multi.IsActive || string.IsNullOrEmpty(e.Text))
        {
            TryAutoCloseBracket(e);
            return;
        }

        e.Handled = true;
        ApplyMultiEdit(MultiSelection.ApplyReplace(EditorBox.Text, _multi.Ranges, e.Text));
    }

    /// <summary>括号自动闭合：开括号补闭括号、光标停在中间；右括号已在右侧时直接跳过。</summary>
    /// <remarks>判定逻辑与 WPF 共用 <see cref="AutoClosingBrackets"/>，只处理 <c>()[]{}</c>。</remarks>
    private void TryAutoCloseBracket(TextInputEventArgs e)
    {
        if (!(_settings?.AutoCloseBrackets ?? true) || string.IsNullOrEmpty(e.Text) || EditorBox.SelectionLength > 0)
        {
            return;
        }

        var caret = EditorBox.CaretOffset;
        var action = AutoClosingBrackets.Decide(EditorBox.Text, caret, e.Text, out var closing);
        if (action == AutoCloseAction.None)
        {
            return;
        }

        e.Handled = true;
        if (action == AutoCloseAction.InsertClosing)
        {
            EditorBox.Document.Insert(caret, e.Text + closing);
            EditorBox.CaretOffset = caret + 1;
        }
        else
        {
            // 跳过已有右括号：只把光标推过去，不再插入一遍。
            EditorBox.CaretOffset = caret + 1;
        }
    }

    private bool TryHandleMultiKey(KeyEventArgs e)
    {
        if (!_multi.IsActive)
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Escape:
                _multi.Clear();
                RefreshMultiHighlights();
                return true;
            case Key.Back:
                ApplyMultiEdit(MultiSelection.ApplyDelete(EditorBox.Text, _multi.Ranges));
                return true;
            case Key.Delete:
                ApplyMultiEdit(MultiSelection.ApplyDelete(EditorBox.Text, _multi.Ranges, forward: true));
                return true;
            case Key.Enter:
                ApplyMultiEdit(MultiSelection.ApplyReplace(EditorBox.Text, _multi.Ranges, DetectNewLine()));
                return true;
            default:
                return false;
        }
    }

    /// <summary>应用批量编辑：整份文本替换 + 光标写回 + 高亮刷新，撤销时算一组。</summary>
    private void ApplyMultiEdit((string Text, IReadOnlyList<TextMatch> Carets) result)
    {
        var document = EditorBox.Document;
        _applyingMulti = true;
        try
        {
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
        }
        finally
        {
            _applyingMulti = false;
        }

        _multi.Set(result.Carets);
        RefreshMultiHighlights();

        if (result.Carets.Count > 0)
        {
            EditorBox.Select(result.Carets[0].Offset, 0);
        }

        EditorBox.Focus();
    }

    /// <summary>附加区间画在背景层；第一处由编辑器自己的选区表示，不重复画。</summary>
    private void RefreshMultiHighlights() =>
        _multiRenderer?.SetMatches(
            _multi.Ranges.Skip(1).Where(range => range.Length > 0).ToArray(),
            null);

}
