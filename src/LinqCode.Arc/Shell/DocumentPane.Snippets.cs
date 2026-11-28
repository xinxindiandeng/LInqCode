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
    // ------------------------------------------------------------------ 代码片段
    // 插入（Ctrl+K）/ 包围（Ctrl+Shift+K）/ 管理；模板与展开规则在 LinqCode.Abstractions.Snippets，与 WPF 端共用。

    /// <summary>插入片段（Ctrl+K）：内置在前，用户片段在后，选中后按当前行缩进展开。</summary>
    public async Task InsertSnippetAsync()
    {
        var snippets = SnippetCatalog.Inserts.Concat(UserSnippetStore.Load()).ToList();
        var snippet = await PickSnippetAsync(snippets, "Dialog.Snippet.InsertTitle").ConfigureAwait(true);
        if (snippet is null)
        {
            return;
        }

        ApplySnippet(
            SnippetText.Expand(snippet, CurrentLineIndent(), EditorBox.SelectedText),
            EditorBox.SelectionStart,
            EditorBox.SelectionLength);
    }

    /// <summary>包围选区（Ctrl+Shift+K）：没有选区时包围光标所在行的内容。</summary>
    public async Task SurroundWithSnippetAsync()
    {
        var document = EditorBox.Document;
        var (start, length) = SurroundTarget(document);
        var selected = length == 0 ? string.Empty : document.GetText(start, length);

        var snippet = await PickSnippetAsync(SnippetCatalog.Surrounds, "Dialog.Snippet.SurroundTitle").ConfigureAwait(true);
        if (snippet is null)
        {
            return;
        }

        ApplySnippet(SnippetText.Expand(snippet, CurrentLineIndent(), selected), start, length);
    }

    /// <summary>管理片段：创建、编辑、删除用户片段。</summary>
    public async Task ManageSnippetsAsync()
    {
        var dialog = new Dialogs.SnippetManagerDialog();
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            await dialog.ShowDialog(owner).ConfigureAwait(true);
        }
        else
        {
            dialog.Show();
        }
    }

    private async Task<CodeSnippet?> PickSnippetAsync(IReadOnlyList<CodeSnippet> snippets, string titleKey)
    {
        if (snippets.Count == 0)
        {
            return null;
        }

        // 复用引用列表当选择器：Range.Start 里塞下标，选中后按它取回片段（列表只回传 SelectedRange）。
        var items = new List<ReferenceListItem>(snippets.Count);
        for (var index = 0; index < snippets.Count; index++)
        {
            items.Add(new ReferenceListItem(snippets[index].Shortcut, snippets[index].Description, new SourceRange(index, 0)));
        }

        var dialog = new Dialogs.FindReferencesDialog(items, Loc?[titleKey], null);
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            await dialog.ShowDialog(owner).ConfigureAwait(true);
        }
        else
        {
            dialog.Show();
        }

        return dialog.SelectedRange is { } choice && choice.Start < snippets.Count
            ? snippets[choice.Start]
            : null;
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

    private static bool IsNestedIn(FoldingSection inner, FoldingSection outer) =>
        !ReferenceEquals(inner, outer)
        && outer.StartOffset <= inner.StartOffset
        && outer.EndOffset >= inner.EndOffset;

}
