using LinqCode.Abstractions.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace LinqCode.AI.Mcp;

internal sealed record McpConnectionTool(
    AIFunction Function,
    string Name,
    string Description,
    bool ReadOnly);

internal interface IMcpConnection : IAsyncDisposable
{
    IReadOnlyList<McpConnectionTool> Tools { get; }
}

internal interface IMcpConnectionFactory
{
    Task<IMcpConnection> ConnectAsync(
        AiMcpServerConfig server,
        CancellationToken cancellationToken);
}

/// <summary>官方 MCP SDK 适配层；stdio 子进程只继承 PATH/HOME 等基础变量。</summary>
internal sealed class McpSdkConnectionFactory : IMcpConnectionFactory
{
    private readonly AiModuleOptions _options;
    private readonly ILoggerFactory _loggerFactory;

    public McpSdkConnectionFactory(
        AiModuleOptions options,
        ILoggerFactory loggerFactory)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
    }

    public async Task<IMcpConnection> ConnectAsync(
        AiMcpServerConfig server,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        IClientTransport transport = CreateTransport(server);
        var client = await McpClient.CreateAsync(
            transport,
            new McpClientOptions
            {
                ClientInfo = new Implementation
                {
                    Name = "LinqCode",
                    Title = "LinqCode AI Assistant",
                    Version = typeof(McpSdkConnectionFactory).Assembly
                        .GetName().Version?.ToString() ?? "1.0",
                },
                InitializationTimeout = _options.McpConnectTimeout,
            },
            _loggerFactory,
            cancellationToken);
        try
        {
            var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
            return new SdkMcpConnection(client, tools);
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    private IClientTransport CreateTransport(AiMcpServerConfig server)
    {
        if (server.Transport == AiMcpTransport.Http)
        {
            var endpoint = McpEndpointGuard.Validate(server.Endpoint);
            return new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = endpoint,
                    Name = server.Name,
                    TransportMode = HttpTransportMode.AutoDetect,
                    ConnectionTimeout = _options.McpConnectTimeout,
                },
                _loggerFactory);
        }

        var environment = StdioClientTransportOptions.GetDefaultEnvironmentVariables();
        return new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = server.Name,
                Command = server.Command,
                Arguments = server.Arguments.ToList(),
                WorkingDirectory = string.IsNullOrWhiteSpace(server.WorkingDirectory)
                    ? null
                    : server.WorkingDirectory,
                InheritEnvironmentVariables = false,
                EnvironmentVariables = environment,
                ShutdownTimeout = TimeSpan.FromSeconds(3),
            },
            _loggerFactory);
    }

    private sealed class SdkMcpConnection : IMcpConnection
    {
        private readonly McpClient _client;

        public SdkMcpConnection(McpClient client, IList<McpClientTool> tools)
        {
            _client = client;
            Tools = tools
                .Select(tool => new McpConnectionTool(
                    tool,
                    tool.Name,
                    tool.Description ?? string.Empty,
                    tool.ProtocolTool.Annotations?.ReadOnlyHint == true))
                .ToList();
        }

        public IReadOnlyList<McpConnectionTool> Tools { get; }

        public ValueTask DisposeAsync() => _client.DisposeAsync();
    }
}