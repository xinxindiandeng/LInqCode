using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.AI.Approval;
using LinqCode.AI.InlineEdit;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Tools;

/// <summary>
/// 把工作区能力映射为 MEAI 工具。所有结果截断；写脚本只生成提案，执行仍走宿主通道。
/// </summary>
public sealed class AiToolCatalog
{
    private readonly AiModuleOptions _options;
    private readonly IScriptWorkspace _workspace;
    private readonly ApprovalGate _approval;
    private readonly EditProposalService? _edits;
    private readonly ISemanticService? _semantic;
    private readonly IAiSchemaAccessor? _schema;
    private readonly IAiScriptRunner? _runner;
    private readonly IAiContextProvider? _context;
    private readonly IAiScriptLibrary? _library;
    private readonly IAiMemoryStore? _memory;
    private readonly IAiSkillCatalog? _skills;

    public AiToolCatalog(
        AiModuleOptions options,
        IScriptWorkspace workspace,
        ApprovalGate approval,
        EditProposalService? edits = null,
        ISemanticService? semantic = null,
        IAiSchemaAccessor? schema = null,
        IAiScriptRunner? runner = null,
        IAiContextProvider? context = null,
        IAiScriptLibrary? library = null,
        IAiMemoryStore? memory = null,
        IAiSkillCatalog? skills = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _approval = approval ?? throw new ArgumentNullException(nameof(approval));
        _edits = edits;
        _semantic = semantic;
        _schema = schema;
        _runner = runner;
        _context = context;
        _library = library;
        _memory = memory;
        _skills = skills;
        Tools = BuildTools();
    }

    public IReadOnlyList<AITool> Tools { get; }

    private IReadOnlyList<AITool> BuildTools() =>
    [
        AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => ReadScriptAsync(cancellationToken),
            "read_script",
            "Read the active script, its document id, version and content hash."),
        AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => ReadSelectionAsync(cancellationToken),
            "read_selection",
            "Read the current editor selection with line numbers."),
        AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => ListScriptsAsync(cancellationToken),
            "list_scripts",
            "List open scripts so you can inspect another tab when needed."),
        AIFunctionFactory.Create(
            (string documentId, CancellationToken cancellationToken) =>
                ReadOtherScriptAsync(documentId, cancellationToken),
            "read_other_script",
            "Read another open script by the id returned from list_scripts."),
        AIFunctionFactory.Create(
            (string? table, CancellationToken cancellationToken) =>
                GetSchemaAsync(table, cancellationToken),
            "get_schema",
            "Get a schema summary for the current connection. Optionally focus on one table."),
        AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => GetCompileErrorsAsync(cancellationToken),
            "get_compile_errors",
            "Get compiler errors and warnings for the current script."),
        AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => GetLastRunSummaryAsync(cancellationToken),
            "get_last_run_summary",
            "Get a summary of the most recent script run, including rows and errors."),
        AIFunctionFactory.Create(
            (string query, CancellationToken cancellationToken) =>
                SearchSamplesAsync(query, cancellationToken),
            "search_samples",
            "Search built-in sample scripts by name or content."),
        AIFunctionFactory.Create(
            (string name, CancellationToken cancellationToken) =>
                ReadSampleAsync(name, cancellationToken),
            "read_sample",
            "Read one built-in sample by the name returned from search_samples."),
        AIFunctionFactory.Create(
            (string newText, CancellationToken cancellationToken) =>
                WriteScriptAsync(newText, cancellationToken),
            "write_script",
            "Propose a full replacement for the current script. Requires user approval."),
        AIFunctionFactory.Create(
            (string newText, CancellationToken cancellationToken) =>
                ReplaceSelectionAsync(newText, cancellationToken),
            "replace_selection",
            "Propose replacing the current selection with new text. Requires user approval."),
        AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => RunScriptAsync(cancellationToken),
            "run_script",
            "Run the current script through the existing execution channel. Requires user approval."),
        AIFunctionFactory.Create(
            (string skillId, CancellationToken cancellationToken) =>
                LoadSkillAsync(skillId, cancellationToken),
            "load_skill",
            "Load a skill's instructions before using domain-specific guidance."),
        AIFunctionFactory.Create(
            (CancellationToken cancellationToken) => ListMemoryAsync(cancellationToken),
            "list_memory",
            "List long-term memory files."),
        AIFunctionFactory.Create(
            (string name, CancellationToken cancellationToken) =>
                ReadMemoryAsync(name, cancellationToken),
            "read_memory",
            "Read a long-term memory file."),
        AIFunctionFactory.Create(
            (string name, string content, string mode, CancellationToken cancellationToken) =>
                WriteMemoryAsync(name, content, mode, cancellationToken),
            "write_memory",
            "Write memory as Markdown. mode must be append or replace; replacing asks for approval."),
    ];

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
            cancellationToken);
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
            var documents = await _library.ListOpenDocumentsAsync(cancellationToken);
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

        var text = await _library.ReadDocumentAsync(documentId, cancellationToken);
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

        var diagnostics = await _semantic.GetDiagnosticsAsync(current, cancellationToken);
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
            cancellationToken);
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
            cancellationToken);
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

        var matches = await _library.SearchSamplesAsync(query ?? string.Empty, cancellationToken);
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

        var text = await _library.ReadSampleAsync(name, cancellationToken);
        return text is null
            ? $"Sample not found: {name}"
            : Truncate($"Sample: {name}\n{text}");
    }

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
            cancellationToken);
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
            cancellationToken);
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
            cancellationToken);
        if (decision == AiApprovalDecision.Denied)
        {
            return "User denied the selection edit. The script is unchanged.";
        }

        PublishProposal(original, updated, diff);
        return "Selection edit proposal created. The user must accept it in the editor.";
    }

    private async Task<string> RunScriptAsync(CancellationToken cancellationToken)
    {
        var decision = await _approval.RequestAsync(
            new AiApprovalRequest(
                "run_script",
                "Run the current script through the existing execution channel.",
                Diff: null,
                IsWrite: true),
            cancellationToken);
        if (decision == AiApprovalDecision.Denied)
        {
            return "User denied script execution. Nothing was run.";
        }

        if (_runner is null)
        {
            return "Script execution is not available in this host.";
        }

        var result = await _runner.RunAsync(cancellationToken);
        return result.Success
            ? Truncate(result.Output)
            : $"Execution failed ({result.ErrorCode ?? AiErrorCodes.ToolFailed}): {Truncate(result.Output)}";
    }

    private async Task<string> LoadSkillAsync(string skillId, CancellationToken cancellationToken)
    {
        if (_skills is null)
        {
            return "Skills are not available in this host.";
        }

        var skills = await _skills.ListAsync(cancellationToken);
        var skill = skills.FirstOrDefault(item =>
            string.Equals(item.Id, skillId, StringComparison.OrdinalIgnoreCase));
        if (skill is null)
        {
            return $"Skill not found: {skillId}";
        }

        if (!skill.Enabled)
        {
            return $"Skill is disabled: {skill.Id}";
        }

        if (!string.IsNullOrWhiteSpace(skill.Error))
        {
            return $"Skill cannot be loaded: {skill.Error}";
        }

        var prompt = await _skills.LoadPromptAsync(skill.Id, cancellationToken);
        return prompt is null
            ? $"Skill has no prompt: {skill.Id}"
            : Truncate($"Loaded skill '{skill.Id}'. Local instruction package follows.\n\n{prompt}");
    }

    private async Task<string> ListMemoryAsync(CancellationToken cancellationToken)
    {
        if (_memory is null)
        {
            return "Memory is not available in this host.";
        }

        var memories = await _memory.ListAsync(cancellationToken);
        return memories.Count == 0
            ? "No memory files."
            : string.Join(
                '\n',
                memories.Select(memory =>
                    $"{memory.Name}\t{memory.Length} chars" +
                    (memory.IsActive ? "\t(active)" : string.Empty)));
    }

    private async Task<string> ReadMemoryAsync(string name, CancellationToken cancellationToken)
    {
        if (_memory is null)
        {
            return "Memory is not available in this host.";
        }

        var text = await _memory.ReadAsync(name, cancellationToken);
        return text is null
            ? $"Memory not found: {name}"
            : Truncate($"Memory: {name}\n{text}");
    }

    private async Task<string> WriteMemoryAsync(
        string name,
        string content,
        string mode,
        CancellationToken cancellationToken)
    {
        if (_memory is null)
        {
            return "Memory is not available in this host.";
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return "Refused: memory content is empty.";
        }

        var append = !string.Equals(mode, "replace", StringComparison.OrdinalIgnoreCase);
        if (!append)
        {
            var existing = await _memory.ReadAsync(name, cancellationToken);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                var decision = await _approval.RequestAsync(
                    new AiApprovalRequest(
                        "write_memory",
                        $"Replace memory '{name}' ({existing.Length} → {content.Length} characters).",
                        Diff: null,
                        IsWrite: true),
                    cancellationToken);
                if (decision == AiApprovalDecision.Denied)
                {
                    return "User denied replacing the memory file.";
                }
            }
        }

        await _memory.WriteAsync(name, content, append, cancellationToken);
        return append
            ? $"Memory updated: {name}."
            : $"Memory replaced: {name}.";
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