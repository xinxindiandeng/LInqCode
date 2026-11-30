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
    // 执行工具：跑当前脚本并汇总输出；超时与取消在此收口。
    private async Task<string> RunScriptAsync(CancellationToken cancellationToken)
    {
        var decision = await _approval.RequestAsync(
            new AiApprovalRequest(
                "run_script",
                "Run the current script through the existing execution channel.",
                Diff: null,
                IsWrite: true),
            cancellationToken).ConfigureAwait(false);
        if (decision == AiApprovalDecision.Denied)
        {
            return "User denied script execution. Nothing was run.";
        }

        if (_runner is null)
        {
            return "Script execution is not available in this host.";
        }

        var result = await _runner.RunAsync(cancellationToken).ConfigureAwait(false);
        return result.Success
            ? Truncate(result.Output)
            : $"Execution failed ({result.ErrorCode ?? AiErrorCodes.ToolFailed}): {Truncate(result.Output)}";
    }
}