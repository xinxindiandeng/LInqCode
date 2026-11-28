using System.Collections.Concurrent;
using LinqCode.Protocol.Plugins;
using LinqCode.Protocol.Rpc;
using LinqCode.TestProcessPlugin;

var pipeName = GetArgument(PluginRpcConstants.PipeArgument);
var token = GetArgument(PluginRpcConstants.TokenArgument);
if (string.IsNullOrEmpty(pipeName) || string.IsNullOrEmpty(token))
{
    Console.Error.WriteLine("usage: LinqCode.TestProcessPlugin --pipe <name> --token <token>");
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

var target = new TestPluginRpc(token);
using var rpc = RpcConnection.CreateRpc(pipe, target);
rpc.StartListening();
try
{
    await rpc.Completion;
}
catch (Exception)
{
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

namespace LinqCode.TestProcessPlugin
{
    public sealed class TestPluginRpc : IPluginRpc
    {
        private readonly string _token;
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _blocks = new(StringComparer.Ordinal);

        public TestPluginRpc(string token) => _token = token;

        public Task<PluginHelloResponse> HelloAsync(PluginHelloRequest request, CancellationToken cancellationToken)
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
                "test.process",
                "1.0.0",
                PluginRpcConstants.CurrentApiVersion,
                ["echo", "fail", "block", "crash", "uppercase"]));
        }

        public async Task<PluginCommandResponse> ExecuteCommandAsync(
            PluginCommandRequest request,
            CancellationToken cancellationToken)
        {
            switch (request.CommandId)
            {
                case "echo":
                    return new PluginCommandResponse(true, null, request.ScriptText);
                case "uppercase":
                    return new PluginCommandResponse(true, null, request.ScriptText?.ToUpperInvariant());
                case "fail":
                    return new PluginCommandResponse(false, "script rejected");
                case "crash":
                    Console.Error.WriteLine("simulated plugin crash");
                    Console.Error.Flush();
                    Environment.Exit(7);
                    return new PluginCommandResponse(false, "unreachable");
                case "block":
                    var block = new CancellationTokenSource();
                    _blocks[request.CommandId] = block;
                    try
                    {
                        await Task.Delay(Timeout.Infinite, block.Token);
                        return new PluginCommandResponse(true);
                    }
                    catch (OperationCanceledException)
                    {
                        return new PluginCommandResponse(false, "canceled");
                    }
                    finally
                    {
                        _blocks.TryRemove(request.CommandId, out _);
                        block.Dispose();
                    }
                default:
                    return new PluginCommandResponse(false, $"unknown command: {request.CommandId}");
            }
        }

        public Task CancelAsync(PluginCancelRequest request, CancellationToken cancellationToken)
        {
            if (_blocks.TryGetValue(request.CommandId, out var block))
            {
                try
                {
                    block.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            return Task.CompletedTask;
        }
    }
}
