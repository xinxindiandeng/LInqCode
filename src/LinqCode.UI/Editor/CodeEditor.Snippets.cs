using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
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
    // ------------------------------------------------------------------ 代码片段
    // 插入（Ctrl+K）/ 包围（Ctrl+Shift+K）共用同一套模板与选择器；
    // 创建、编辑、删除走 SnippetManagerDialog，落盘在 UserSnippetStore。

    /// <summary>插入片段（Ctrl+K）：内置片段在前，用户片段在后。</summary>
    public void InsertSnippet()
    {
        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        var snippets = SnippetCatalog.Inserts.Concat(UserSnippetStore.Load()).ToList();
        ShowSnippetPicker(snippets, "Dialog.Snippet.InsertTitle", snippet =>
            ApplySnippet(
                SnippetText.Expand(snippet, CurrentLineIndent(), EditorBox.SelectedText),
                EditorBox.SelectionStart,
                EditorBox.SelectionLength));
    }

    /// <summary>包围选区（Ctrl+Shift+K）：没有选区时包围光标所在行的内容。</summary>
    public void SurroundWithSnippet()
    {
        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        var document = EditorBox.Document;
        var (start, length) = SurroundTarget(document);
        var selected = length == 0 ? string.Empty : document.GetText(start, length);
        var indent = CurrentLineIndent();

        ShowSnippetPicker(SnippetCatalog.Surrounds, "Dialog.Snippet.SurroundTitle", snippet =>
            ApplySnippet(SnippetText.Expand(snippet, indent, selected), start, length));
    }

    /// <summary>管理片段：创建、编辑、删除用户片段。</summary>
    public void ManageSnippets()
    {
        var dialog = new SnippetManagerDialog { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
    }

    private void ShowSnippetPicker(IReadOnlyList<CodeSnippet> snippets, string titleKey, Action<CodeSnippet> apply)
    {
        if (snippets.Count == 0)
        {
            return;
        }

        // 复用引用列表当选择器：Range.Start 里塞下标，选中后按它取回片段（列表只回传 SelectedRange）。
        var items = new List<ReferenceListItem>(snippets.Count);
        for (var index = 0; index < snippets.Count; index++)
        {
            items.Add(new ReferenceListItem(snippets[index].Shortcut, snippets[index].Description, new SourceRange(index, 0)));
        }

        var dialog = new FindReferencesDialog(items, LocalizationHub.Current?[titleKey], null)
        {
            Owner = Window.GetWindow(this),
        };

        if (dialog.ShowDialog() == true && dialog.SelectedRange is { } choice && choice.Start < snippets.Count)
        {
            apply(snippets[choice.Start]);
        }
    }

    /// <summary>把展开结果写进文档并恢复光标/选区（一次撤销即可回退，与格式化一致）。</summary>
    private void ApplySnippet(SnippetExpansion expansion, int start, int length)
    {
        var document = EditorBox.Document;
        if (start < 0 || length < 0 || start + length > document.TextLength)
        {
            return;
        }

        document.UndoStack.StartUndoGroup();
        try
        {
            document.Replace(start, length, expansion.Text);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.CaretOffset = Math.Clamp(start + expansion.CaretOffset, 0, document.TextLength);
        if (expansion.SelectionLength > 0)
        {
            EditorBox.Select(
                Math.Clamp(start + expansion.SelectionStart, 0, document.TextLength),
                expansion.SelectionLength);
        }

        EditorBox.Focus();
    }

    /// <summary>当前行的前导空白：多行片段按它对齐。</summary>
    private string CurrentLineIndent()
    {
        var document = EditorBox.Document;
        var line = document.GetLineByOffset(EditorBox.CaretOffset);
        var text = document.GetText(line.Offset, line.Length);
        return text[..(text.Length - text.TrimStart().Length)];
    }

    /// <summary>包围目标：有选区用选区，否则用光标所在行去掉前导空白后的内容。</summary>
    private (int Start, int Length) SurroundTarget(TextDocument document)
    {
        if (EditorBox.SelectionLength > 0)
        {
            return (EditorBox.SelectionStart, EditorBox.SelectionLength);
        }

        var line = document.GetLineByOffset(EditorBox.CaretOffset);
        var text = document.GetText(line.Offset, line.Length);
        var indent = text.Length - text.TrimStart().Length;
        return (line.Offset + indent, line.Length - indent);
    }

}
