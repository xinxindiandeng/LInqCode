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
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    // ------------------------------------------------------------------ 多光标
    // 对应参考实现的 5 条多光标命令。AvalonEdit 只有单光标，所以这里自己维护一组等长区间：
    // 附加区间用标记层画出来，输入/退格在这里统一改写整份文本。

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

    /// <summary>没在多选区状态时，用当前选区（或光标处单词）起一个。</summary>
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

    /// <summary>当前选区；没有选区时取光标所在单词。</summary>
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
    private void OnMultiTextEntering(object sender, TextCompositionEventArgs e)
    {
        if (!_multi.IsActive || string.IsNullOrEmpty(e.Text))
        {
            TryAutoCloseBracket(e);
            return;
        }

        e.Handled = true;
        ApplyMultiEdit(MultiSelection.ApplyReplace(EditorBox.Text, _multi.Ranges, e.Text));
    }

    /// <summary>括号自动闭合：开括号补闭括号，光标停在中间；右括号已在右侧时直接跳过。</summary>
    /// <remarks>只处理 <c>()[]{}</c>，判定逻辑与 Arc 共用 <see cref="AutoClosingBrackets"/>。</remarks>
    private void TryAutoCloseBracket(TextCompositionEventArgs e)
    {
        if (!AutoCloseBrackets || string.IsNullOrEmpty(e.Text) || EditorBox.SelectionLength > 0)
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

    /// <summary>多选区激活时的 Esc / 退格 / 删除 / 回车。</summary>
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

    private string DetectNewLine() => EditorBox.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>应用批量编辑：整份文本替换 + 光标写回 + 边栏刷新，撤销时算一组。</summary>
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

        // 编辑后仍然保持多光标：继续打字会落到每一处；零长度区间不再参与"找下一处"。
        _multi.Set(result.Carets);
        RefreshMultiHighlights();

        if (result.Carets.Count > 0)
        {
            EditorBox.Select(result.Carets[0].Offset, 0);
        }

        EditorBox.Focus();
    }

    /// <summary>附加区间画在标记层；第一处就是编辑器自己的选区，不重复画。</summary>
    private void RefreshMultiHighlights()
    {
        _markerService.RemoveAll(marker => marker.MarkerType == TextMarkerType.MultiSelection);
        foreach (var range in _multi.Ranges.Skip(1).Where(range => range.Length > 0))
        {
            _markerService.Create(range.Offset, range.Length, TextMarkerType.MultiSelection);
        }
    }

    /// <summary>
    /// 显式请求补全（Ctrl+Space）：按上下文的目标类型重排候选。
    /// </summary>
    /// <remarks>
    /// 弹窗已经打开时先关再开："我按了第二次"意味着"把完整列表还给我"——
    /// 若什么都不做，用户就得多按一次 Esc 才能回到未过滤状态。
    /// </remarks>
    public void ShowCompletion()
    {
        _suppressAutoCompletion = false;
        _completion.Close();
        _parameterHint.Hide();
        _ = _completion.OpenAsync(CompletionMode.Context);
    }

}
