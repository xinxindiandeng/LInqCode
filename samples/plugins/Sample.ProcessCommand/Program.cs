using System.Collections.Concurrent;
using LinqCode.Protocol.Plugins;
using LinqCode.Protocol.Rpc;
using Sample.ProcessCommand;

// 进程插件示例：宿主用 --pipe / --token 启动本程序，双方通过命名管道上的
// JSON-RPC 通信。程序只依赖 LinqCode.Protocol，不引用任何宿主实现。
var pipeName = GetArgument(PluginRpcConstants.PipeArgument);
var token = GetArgument(PluginRpcConstants.TokenArgument);
if (string.IsNullOrEmpty(pipeName) || string.IsNullOrEmpty(token))
{
    Console.Error.WriteLine("usage: Sample.ProcessCommand --pipe <name> --token <token>");
    return 2;
}

await using var pipe = PluginRpcConnection.CreateClientStream(pipeName);
using (var connectTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
{
    try
    {
        await pipe.ConnectAsync(connectTimeout.Token);
    }
    catch (OperationCanceledException)
    {
        Console.Error.WriteLine("pipe connect timeout");
        return 3;
    }
}

using var rpc = RpcConnection.CreateRpc(pipe, new SamplePluginRpc(token));
rpc.StartListening();

try
{
    await rpc.Completion;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 4;
}

return 0;

string? GetArgument(string name)
{
    for (var index = 0; index < args.Length - 1; index++)
    {
        if (string.Equals(args[index], name, StringComparison.Ordinal))
        {
            return args[index + 1];
        }
    }

    return null;
}

namespace Sample.ProcessCommand
{
    /// <summary>示例实现：只提供一条把脚本转大写的命令，用来演示请求/响应与取消。</summary>
    public sealed class SamplePluginRpc : IPluginRpc
    {
        private const string UppercaseCommand = "sample.uppercase";

        private readonly string _token;
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new(StringComparer.Ordinal);

        public SamplePluginRpc(string token) => _token = token;

        public Task<PluginHelloResponse> HelloAsync(
            PluginHelloRequest request,
            CancellationToken cancellationToken)
        {
            if (!string.Equals(request.Token, _token, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("invalid handshake token");
            }

            if (!Version.TryParse(request.ApiVersion, out var api) || api.Major != 1)
            {
                throw new InvalidOperationException($"unsupported api version: {request.ApiVersion}");
            }

            return Task.FromResult(new PluginHelloResponse(
                "sample.process-command",
                "1.0.0",
                PluginRpcConstants.CurrentApiVersion,
                [UppercaseCommand]));
        }

        public async Task<PluginCommandResponse> ExecuteCommandAsync(
            PluginCommandRequest request,
            CancellationToken cancellationToken)
        {
            if (!string.Equals(request.CommandId, UppercaseCommand, StringComparison.Ordinal))
            {
                return new PluginCommandResponse(false, $"unknown command: {request.CommandId}");
            }

            if (request.ScriptText is null)
            {
                return new PluginCommandResponse(false, "current script is empty");
            }

            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _running[request.CommandId] = cancellation;
            try
            {
                var transformed = await Task.Run(
                        () => request.ScriptText.ToUpperInvariant(),
                        cancellation.Token)
                    .ConfigureAwait(false);
                return new PluginCommandResponse(true, null, transformed);
            }
            finally
            {
                _running.TryRemove(request.CommandId, out _);
                cancellation.Dispose();
            }
        }

        public Task CancelAsync(PluginCancelRequest request, CancellationToken cancellationToken)
        {
            if (_running.TryGetValue(request.CommandId, out var running))
            {
                try
                {
                    running.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            return Task.CompletedTask;
        }
    }
}
