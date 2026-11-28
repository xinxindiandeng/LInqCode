using LinqCode.Protocol.Messages;
using PolyType;
using StreamJsonRpc;

namespace LinqCode.Protocol.Rpc;

/// <summary>客户端 → 宿主的 RPC 契约。方法名即 JSON-RPC 方法名。</summary>
[JsonRpcContract]
[GenerateShape(IncludeMethods = MethodShapeFlags.PublicInstance)]
public partial interface IHostRpc
{
    Task<HelloResponse> HelloAsync(HelloRequest request, CancellationToken cancellationToken);

    Task<ExecuteQueryResponse> ExecuteAsync(ExecuteQueryRequest request, CancellationToken cancellationToken);

    Task CancelAsync(CancelQueryRequest request, CancellationToken cancellationToken);

    Task<PingResponse> PingAsync(CancellationToken cancellationToken);

    Task ShutdownAsync(string reason, CancellationToken cancellationToken);
}
