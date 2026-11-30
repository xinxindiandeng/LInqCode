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
    // 知识类工具：技能加载与长期记忆的读、列、写。
    private async Task<string> LoadSkillAsync(string skillId, CancellationToken cancellationToken)
    {
        if (_skills is null)
        {
            return "Skills are not available in this host.";
        }

        var skills = await _skills.ListAsync(cancellationToken).ConfigureAwait(false);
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

        var prompt = await _skills.LoadPromptAsync(skill.Id, cancellationToken).ConfigureAwait(false);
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

        var memories = await _memory.ListAsync(cancellationToken).ConfigureAwait(false);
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

        var text = await _memory.ReadAsync(name, cancellationToken).ConfigureAwait(false);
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
            var existing = await _memory.ReadAsync(name, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                var decision = await _approval.RequestAsync(
                    new AiApprovalRequest(
                        "write_memory",
                        $"Replace memory '{name}' ({existing.Length} → {content.Length} characters).",
                        Diff: null,
                        IsWrite: true),
                    cancellationToken).ConfigureAwait(false);
                if (decision == AiApprovalDecision.Denied)
                {
                    return "User denied replacing the memory file.";
                }
            }
        }

        await _memory.WriteAsync(name, content, append, cancellationToken).ConfigureAwait(false);
        return append
            ? $"Memory updated: {name}."
            : $"Memory replaced: {name}.";
    }
}