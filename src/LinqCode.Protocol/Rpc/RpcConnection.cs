using System.IO.Pipes;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using StreamJsonRpc;

namespace LinqCode.Protocol.Rpc;

/// <summary>StreamJsonRpc 连接工厂。统一 System.Text.Json 序列化选项。</summary>
public static class RpcConnection
{
    public static JsonSerializerOptions CreateJsonOptions() => new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // 默认编码器会把中文转成 \uXXXX，跨进程载荷接近翻倍；输出端仍各自做 HTML 转义。
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static JsonRpc CreateRpc(Stream duplex, object? localTarget = null)
    {
        ArgumentNullException.ThrowIfNull(duplex);

        var formatter = new SystemTextJsonFormatter { JsonSerializerOptions = CreateJsonOptions() };
        var handler = new HeaderDelimitedMessageHandler(duplex, duplex, formatter);
        var rpc = new JsonRpc(handler);
        if (localTarget is not null)
        {
            rpc.AddLocalRpcTarget(localTarget);
        }

        return rpc;
    }

    public static NamedPipeServerStream CreateServerStream(string sessionId) =>
        new(
            ProtocolConstants.PipePrefix + sessionId,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
