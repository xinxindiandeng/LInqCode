using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

public sealed partial class SemanticEditor
{
    /// <summary>用语义服务的编辑结果重排当前文档（Ctrl+Shift+F）。</summary>
    public async Task FormatAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        IReadOnlyList<TextEdit> edits;
        try
        {
            edits = await service.FormatAsync(document.CreateSnapshot(), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        ApplyEdits(edits);
    }

    /// <summary>重命名光标处的符号（F2）：先问新名字，再整份应用语义服务的编辑。</summary>
    public async Task RenameAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        if (TopLevel.GetTopLevel(_editor) is not Window owner)
        {
            return;
        }

        var current = WordAt(_editor.CaretOffset);
        var dialog = new InputDialog(Loc("Editor.Rename") ?? "重命名", "新名称：", current);
        var newName = await dialog.ShowDialog<string?>(owner).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(newName)
            || string.Equals(newName.Trim(), current, StringComparison.Ordinal))
        {
            return;
        }

        RenameResult result;
        try
        {
            result = await service
                .RenameAsync(document.CreateSnapshot(), _editor.CaretOffset, newName.Trim(), CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(owner, ex.Message).ConfigureAwait(true);
            return;
        }

        if (!result.Success)
        {
            await MessageDialog.ShowAsync(
                    owner,
                    result.ErrorMessage ?? Loc("Editor.RenameFailed") ?? "重命名失败。")
                .ConfigureAwait(true);
            return;
        }

        ApplyEdits(result.Edits);
    }

    private void ApplyEdits(IReadOnlyList<TextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return;
        }

        var document = _editor.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            // 从后往前改：前面的偏移不会因为后面的插入/删除而失效。
            foreach (var edit in edits.OrderByDescending(item => item.Start))
            {
                if (edit.Start < 0 || edit.Length < 0 || edit.Start + edit.Length > document.TextLength)
                {
                    continue;
                }

                document.Replace(edit.Start, edit.Length, edit.NewText);
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }
    }

    private string WordAt(int offset)
    {
        var text = _editor.Text;
        var start = Math.Clamp(offset, 0, text.Length);
        while (start > 0 && IsIdentifierChar(text[start - 1]))
        {
            start--;
        }

        var end = Math.Clamp(offset, 0, text.Length);
        while (end < text.Length && IsIdentifierChar(text[end]))
        {
            end++;
        }

        return text[start..end];
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';
}
