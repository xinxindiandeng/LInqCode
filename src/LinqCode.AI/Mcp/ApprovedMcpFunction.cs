using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Approval;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LinqCode.AI.Mcp;

/// <summary>所有 MCP 调用都按写操作审批；服务器自称只读也不作为信任依据。</summary>
internal sealed class ApprovedMcpFunction : AIFunction
{
    private readonly AIFunction _inner;
    private readonly ApprovalGate _approval;
    private readonly ILogger _logger;
    private readonly string _serverName;
    private readonly string _toolName;
    private readonly string _qualifiedName;
    private readonly string _approvalKey;
    private readonly int _maxResultChars;

    public ApprovedMcpFunction(
        AIFunction inner,
        string qualifiedName,
        AiMcpServerConfig server,
        string configFingerprint,
        ApprovalGate approval,
        ILogger logger,
        int maxResultChars)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _approval = approval ?? throw new ArgumentNullException(nameof(approval));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _serverName = server.Name;
        _toolName = inner.Name;
        _qualifiedName = qualifiedName;
        _approvalKey = $"{qualifiedName}.{configFingerprint[..Math.Min(8, configFingerprint.Length)]}";
        _maxResultChars = Math.Max(256, maxResultChars);
    }

    public override string Name => _qualifiedName;

    public override string Description =>
        $"External MCP tool '{_toolName}' from server '{_serverName}'. " +
        "Every call requires explicit user approval. " +
        _inner.Description;

    public override JsonElement JsonSchema => _inner.JsonSchema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        var argumentJson = JsonSerializer.Serialize(
            arguments.ToDictionary(pair => pair.Key, pair => pair.Value));
        var summary =
            $"{_serverName} · {_toolName}\n{Truncate(argumentJson, 800)}";
        var decision = await _approval.RequestAsync(
            new AiApprovalRequest(_approvalKey, summary, null, IsWrite: true),
            cancellationToken).ConfigureAwait(false);
        if (decision == AiApprovalDecision.Denied)
        {
            _logger.LogInformation(
                "MCP tool {Server}/{Tool} denied by user",
                _serverName,
                _toolName);
            return "The user denied this MCP tool call.";
        }

        try
        {
            var result = await _inner.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation(
                "MCP tool {Server}/{Tool} completed",
                _serverName,
                _toolName);
            return McpResultFormatter.Format(result, _maxResultChars);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                "MCP tool {Server}/{Tool} failed: {Error}",
                _serverName,
                _toolName,
                Redactor.Redact(exception.Message));
            throw;
        }
    }

    private static string Truncate(string text, int limit) =>
        text.Length <= limit ? text : text[..limit] + "…";
}