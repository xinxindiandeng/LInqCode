using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.AI.Approval;
using LinqCode.AI.InlineEdit;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Tools;

public sealed partial class AiToolCatalog
{
    // 写入工具与差异预览：改脚本、替换选区、发布提案、渲染 diff、截断长文本。
    private async Task<string> WriteScriptAsync(
        string newText,
        CancellationToken cancellationToken)
    {
        var current = _workspace.Current;
        if (current is null)
        {
            return "No script is open.";
        }

        if (string.IsNullOrWhiteSpace(newText))
        {
            return "Refused: the proposed script is empty.";
        }

        var original = current.Document.Code;
        var diff = DiffService.Compute(original, newText);
        var decision = await _approval.RequestAsync(
            new AiApprovalRequest(
                "write_script",
                $"Replace the current script ({original.Length} → {newText.Length} characters).",
                FormatDiff(diff),
                IsWrite: true),
            cancellationToken).ConfigureAwait(false);
        if (decision == AiApprovalDecision.Denied)
        {
            return "User denied the write. The script is unchanged. Do not claim the edit was applied.";
        }

        PublishProposal(original, newText, diff);
        return "Edit proposal created. The user must accept it in the editor before it is applied. " +
            $"Changed hunks: {diff.Count}.";
    }

    private async Task<string> ReplaceSelectionAsync(
        string newText,
        CancellationToken cancellationToken)
    {
        var current = _workspace.Current;
        if (current is null)
        {
            return "No script is open.";
        }

        if (_context is null)
        {
            return "Selection access is not available in this host.";
        }

        var snapshot = await _context.GetSnapshotAsync(
            includeSelection: true,
            includeLastRun: false,
            cancellationToken).ConfigureAwait(false);
        var selection = snapshot.Selection;
        if (selection is null || selection.Length == 0)
        {
            return "No text is selected in the editor.";
        }

        var original = current.Document.Code;
        if (selection.StartOffset < 0 ||
            selection.StartOffset + selection.Length > original.Length ||
            !string.Equals(
                original.Substring(selection.StartOffset, selection.Length),
                selection.Text,
                StringComparison.Ordinal))
        {
            return "The selection changed while preparing the edit. Please retry.";
        }

        var updated = original.Remove(selection.StartOffset, selection.Length)
            .Insert(selection.StartOffset, newText ?? string.Empty);
        var diff = DiffService.Compute(original, updated);
        var decision = await _approval.RequestAsync(
            new AiApprovalRequest(
                "replace_selection",
                $"Replace selection lines {selection.StartLine}-{selection.EndLine} " +
                $"({selection.Length} → {newText?.Length ?? 0} characters).",
                FormatDiff(diff),
                IsWrite: true),
            cancellationToken).ConfigureAwait(false);
        if (decision == AiApprovalDecision.Denied)
        {
            return "User denied the selection edit. The script is unchanged.";
        }

        PublishProposal(original, updated, diff);
        return "Selection edit proposal created. The user must accept it in the editor.";
    }

    private void PublishProposal(string original, string proposed, IReadOnlyList<AiDiffHunk> diff)
    {
        var proposal = new AiEditProposal(
            _workspace.DocumentId ?? "(unsaved)",
            _workspace.Version,
            _workspace.ContentHash,
            original,
            proposed,
            diff);
        _edits?.Publish(proposal);
    }

    private string FormatDiff(IReadOnlyList<AiDiffHunk> hunks)
    {
        var text = new StringBuilder();
        foreach (var hunk in hunks.Take(20))
        {
            text.Append("@@ -")
                .Append(hunk.OldStart)
                .Append(',')
                .Append(hunk.OldLength)
                .Append(" +")
                .Append(hunk.NewStart)
                .Append(',')
                .Append(hunk.NewLength)
                .AppendLine(" @@");
            foreach (var line in hunk.OldText.Split('\n').Where(line => line.Length > 0))
            {
                text.Append('-').AppendLine(line);
            }

            foreach (var line in hunk.NewText.Split('\n').Where(line => line.Length > 0))
            {
                text.Append('+').AppendLine(line);
            }
        }

        return Truncate(text.ToString());
    }

    private string Truncate(string value) =>
        value.Length <= _options.MaxToolResultChars
            ? value
            : value[.._options.MaxToolResultChars] + "\n… (truncated)";
}