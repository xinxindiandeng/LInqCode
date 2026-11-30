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
    // 只读工具：当前脚本/选区、脚本列表、编译错误、schema、上次运行摘要、样例。
    private Task<string> ReadScriptAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = _workspace.Current;
        if (current is null)
        {
            return Task.FromResult("No script is open.");
        }

        var code = current.Document.Code;
        return Task.FromResult(
            $"Document: {_workspace.DocumentId ?? "(unsaved)"} v{_workspace.Version} " +
            $"hash={_workspace.ContentHash[..Math.Min(16, _workspace.ContentHash.Length)]}\n" +
            Truncate(code));
    }

    private async Task<string> ReadSelectionAsync(CancellationToken cancellationToken)
    {
        if (_context is null)
        {
            return "Selection access is not available in this host.";
        }

        var snapshot = await _context.GetSnapshotAsync(
            includeSelection: true,
            includeLastRun: false,
            cancellationToken).ConfigureAwait(false);
        var selection = snapshot.Selection;
        if (selection is null || string.IsNullOrWhiteSpace(selection.Text))
        {
            return "No text is selected in the editor.";
        }

        return $"Selection lines {selection.StartLine}:{selection.StartColumn}-" +
            $"{selection.EndLine}:{selection.EndColumn}\n{Truncate(selection.Text)}";
    }

    private async Task<string> ListScriptsAsync(CancellationToken cancellationToken)
    {
        if (_library is not null)
        {
            var documents = await _library.ListOpenDocumentsAsync(cancellationToken).ConfigureAwait(false);
            if (documents.Count > 0)
            {
                return string.Join(
                    '\n',
                    documents.Select(document =>
                        $"{document.Id}\t{document.Title}\t{document.Length} chars" +
                        (document.IsActive ? "\t(active)" : string.Empty)));
            }
        }

        var current = _workspace.Current;
        return current is null
            ? "No script is open."
            : $"{_workspace.DocumentId ?? "(unsaved)"}\t(active)\t{current.Document.Code.Length} chars";
    }

    private async Task<string> ReadOtherScriptAsync(
        string documentId,
        CancellationToken cancellationToken)
    {
        if (_library is null)
        {
            return "Other open scripts are not available in this host.";
        }

        var text = await _library.ReadDocumentAsync(documentId, cancellationToken).ConfigureAwait(false);
        return text is null
            ? $"Script not found: {documentId}"
            : Truncate($"Document: {documentId}\n{text}");
    }

    private async Task<string> GetCompileErrorsAsync(CancellationToken cancellationToken)
    {
        var current = _workspace.Current;
        if (current is null)
        {
            return "No script is open.";
        }

        if (_semantic is null)
        {
            return "Semantic diagnostics are not available in this host.";
        }

        var diagnostics = await _semantic.GetDiagnosticsAsync(current, cancellationToken).ConfigureAwait(false);
        var errors = diagnostics
            .Where(item => item.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Select(item =>
                $"{item.StartLine}:{item.StartColumn} {item.Severity} {item.Id}: {item.Message}")
            .ToArray();
        return errors.Length == 0
            ? "No compiler errors or warnings."
            : Truncate(string.Join('\n', errors));
    }

    private async Task<string> GetSchemaAsync(string? table, CancellationToken cancellationToken)
    {
        if (_schema is null)
        {
            return "Schema access is not available in this host.";
        }

        var summary = await _schema.GetSummaryAsync(
            string.IsNullOrWhiteSpace(table) ? null : table,
            cancellationToken).ConfigureAwait(false);
        return Truncate(summary);
    }

    private async Task<string> GetLastRunSummaryAsync(CancellationToken cancellationToken)
    {
        if (_context is null)
        {
            return "Last run summary is not available in this host.";
        }

        var snapshot = await _context.GetSnapshotAsync(
            includeSelection: false,
            includeLastRun: true,
            cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(snapshot.LastRunSummary)
            ? "The current script has not been run in this session."
            : Truncate(snapshot.LastRunSummary);
    }

    private async Task<string> SearchSamplesAsync(string query, CancellationToken cancellationToken)
    {
        if (_library is null)
        {
            return "Sample search is not available in this host.";
        }

        var matches = await _library.SearchSamplesAsync(query ?? string.Empty, cancellationToken).ConfigureAwait(false);
        return matches.Count == 0
            ? "No samples matched."
            : string.Join(
                '\n',
                matches.Take(20).Select(sample =>
                    $"{sample.Name}\t{sample.Length} chars\t{sample.Path}"));
    }

    private async Task<string> ReadSampleAsync(string name, CancellationToken cancellationToken)
    {
        if (_library is null)
        {
            return "Sample access is not available in this host.";
        }

        var text = await _library.ReadSampleAsync(name, cancellationToken).ConfigureAwait(false);
        return text is null
            ? $"Sample not found: {name}"
            : Truncate($"Sample: {name}\n{text}");
    }
}