using System.IO.Pipes;

namespace LinqCode.Protocol.Plugins;

/// <summary>进程插件命名管道：宿主建服务端，子进程按名称连接。</summary>
public static class PluginRpcConnection
{
    public static NamedPipeServerStream CreateServerStream(string pipeName) =>
        new(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    public static NamedPipeClientStream CreateClientStream(string pipeName) =>
        new(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
}
