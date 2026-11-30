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
    // 工具清单：每个 AIFunction 的名字、说明、参数 schema 都在这里声明。加工具只改这一处。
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
}