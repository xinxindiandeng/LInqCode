using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Queries;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    public void FocusEditor() => EditorBox.Focus();

    /// <summary>当前光标行号（从 1 开始），供“转到行”对话框预填。</summary>
    public int CaretLine => EditorBox.TextArea.Caret.Line;

    /// <summary>当前选区快照；无选区时返回 null。行列为 1 基，偏移量为 0 基。</summary>
    public AiEditorSelection? GetAiSelection()
    {
        var length = EditorBox.SelectionLength;
        if (length <= 0)
        {
            return null;
        }

        var offset = EditorBox.SelectionStart;
        var start = EditorBox.Document.GetLocation(offset);
        var end = EditorBox.Document.GetLocation(offset + length);
        return new AiEditorSelection(
            EditorBox.SelectedText,
            start.Line,
            start.Column,
            end.Line,
            end.Column,
            offset,
            length);
    }

    // ---- 菜单动作：由 MainWindow 的菜单点击转发到这里 ----

    public void UndoEdit() => EditorBox.Undo();

    public void RedoEdit() => EditorBox.Redo();

    public void CutSelection() => EditorBox.Cut();

    public void CopySelection() => EditorBox.Copy();

    /// <summary>
    /// 把选中的代码复制成 Markdown 围栏块（粘到 StackOverflow / 文档里直接用）。
    /// 返回 false 表示没有选中内容，由菜单层提示用户先选中。
    /// </summary>
    public bool CopySelectionAsMarkdown(QueryKind kind)
    {
        var markdown = CodeClipboardText.MarkdownCodeBlock(
            EditorBox.SelectedText,
            CodeClipboardText.LanguageTag(kind));
        if (markdown.Length == 0)
        {
            return false;
        }

        Clipboard.SetText(markdown);
        return true;
    }

    public void PasteFromClipboard() => EditorBox.Paste();

    /// <summary>
    /// 把剪贴板文本按 C# 字符串字面量粘贴到光标处（多行文本变成带 <c>\n</c> 的一行）。
    /// 返回 false 表示剪贴板里没有文本。
    /// </summary>
    public bool PasteAsEscapedString()
    {
        var text = Clipboard.GetText();
        return !string.IsNullOrEmpty(text) && InsertTextAtCaret(CodeClipboardText.StringLiteral(text));
    }

    public void SelectAllText() => EditorBox.SelectAll();

    /// <summary>当前选中文本（无选中返回空串）：执行选中、用所选内容查找都读它。</summary>
    public string GetSelectedText() => EditorBox.SelectedText;

    /// <summary>
    /// 在光标处插入一段文本（有选区则替换），插完把光标放到文本末尾。返回是否真的写进去了。
    /// </summary>
    /// <remarks>
    /// 【为什么不用 <c>EditorBox.SelectedText = text</c>】它会把插入与「清空选区」分成两步，
    /// 撤销栈里留下两条记录，Ctrl+Z 要按两次才回到插入前。
    /// 这里显式包一个撤销组，与整行移动/注释那一族动作同一种落地方式。
    /// <para>
    /// 图表下钻用它带分类名：插完光标停在字面量之后，用户接着敲 <c>==</c> 就能继续写。
    /// </para>
    /// </remarks>
    public bool InsertTextAtCaret(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var document = EditorBox.Document;
        var start = Math.Clamp(EditorBox.SelectionStart, 0, document.TextLength);
        var length = Math.Clamp(EditorBox.SelectionLength, 0, document.TextLength - start);

        document.UndoStack.StartUndoGroup();
        try
        {
            document.Replace(start, length, text);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.CaretOffset = Math.Clamp(start + text.Length, 0, document.TextLength);
        EditorBox.Focus();
        return true;
    }

    /// <summary>在文档末尾追加一段文本（一次撤销组）。用于插入 XUnit 入口方法这类整段脚手架。</summary>
    public bool InsertTextAtEnd(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var document = EditorBox.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            document.Insert(document.TextLength, text);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.CaretOffset = document.TextLength;
        EditorBox.Focus();
        return true;
    }

    /// <summary>切换选中行的行注释；无选区时作用于光标所在行。</summary>
    public void ToggleCommentSelection() =>
        ApplyOperation(EditorTextOperations.ToggleComment(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength));

    public void CommentSelection() =>
        ApplyOperation(EditorTextOperations.SetComment(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength,
            comment: true));

    public void UncommentSelection() =>
        ApplyOperation(EditorTextOperations.SetComment(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength,
            comment: false));

    public void DuplicateSelectedLines() =>
        ApplyOperation(EditorTextOperations.DuplicateLines(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength));

    /// <summary>把选中行包进花括号（Ctrl+B）。</summary>
    public void BracifySelection() =>
        ApplyOperation(EditorTextOperations.Bracify(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength));

    public void MoveSelectedLines(int direction) =>
        ApplyOperation(EditorTextOperations.MoveLines(
            EditorBox.Text,
            EditorBox.SelectionStart,
            EditorBox.SelectionLength,
            direction));

    /// <summary>在光标行切换断点（与编辑器左侧边栏点击一致）。</summary>
    public void ToggleBreakpointAtCaret() => ToggleBreakpoint(EditorBox.TextArea.Caret.Line);

}
