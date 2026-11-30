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
            cancellationToken).ConfigureAwait(false);
        try
        {
            var tools = await client.ListToolsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return new SdkMcpConnection(client, tools);
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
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

        // 白名单来自 SDK 的 GetDefaultEnvironmentVariables（PATH / HOME 之类），**不含 DOTNET_ROOT**。
        // 少了它，子进程里的 .NET apphost 只能去「默认安装位置」找 runtime：
        // Windows 还能查注册表，Linux 的 /usr/share/dotnet 通常正好就是默认位置，
        // 而 macOS 的默认位置是 /usr/local/share/dotnet —— 用 ~/.dotnet 装 runtime 的机器
        // （CI 与不少开发者都是）会立刻 exit 131 并打印 missing_runtime=true。
        // MCP 服务器用 .NET 写很常见，所以把 runtime 定位变量显式透传。
        var environment = StdioClientTransportOptions.GetDefaultEnvironmentVariables();
        CopyIfSet(environment, "DOTNET_ROOT");
        CopyIfSet(environment, "DOTNET_ROOT_X64");
        CopyIfSet(environment, "DOTNET_ROOT_ARM64");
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

    /// <summary>把宿主里有值的环境变量补进子进程环境（子进程默认不继承）。</summary>
    private static void CopyIfSet(IDictionary<string, string?> environment, string name)
    {
        if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
        {
            environment[name] = value;
        }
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