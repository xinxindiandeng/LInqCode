using PolyType;
using StreamJsonRpc;

namespace LinqCode.Protocol.Plugins;

/// <summary>进程插件 RPC 契约。v1 只支持命令贡献，异常不跨进程序列化。</summary>
[JsonRpcContract]
[GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IPluginRpc
{
    Task<PluginHelloResponse> HelloAsync(PluginHelloRequest request, CancellationToken cancellationToken);

    Task<PluginCommandResponse> ExecuteCommandAsync(PluginCommandRequest request, CancellationToken cancellationToken);

    Task CancelAsync(PluginCancelRequest request, CancellationToken cancellationToken);
}

public static class PluginRpcConstants
{
    public const string CurrentApiVersion = "1.0";

    public const string PipeArgument = "--pipe";

    public const string TokenArgument = "--token";
}

public sealed record PluginHelloRequest(
    string Token,
    string HostVersion,
    string ApiVersion);

public sealed record PluginHelloResponse(
    string PluginId,
    string PluginVersion,
    string ApiVersion,
    IReadOnlyList<string> Commands);

public sealed record PluginCommandRequest(
    string CommandId,
    string? FilePath,
    string? ScriptText);

public sealed record PluginCommandResponse(
    bool Success,
    string? Message = null,
    string? ScriptText = null);

public sealed record PluginCancelRequest(string CommandId);
