using System.Text;
using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.AI;
using LinqCode.AI.Approval;
using LinqCode.AI.Mcp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.AI.Tests;

/// <summary>MCP 组件的纯函数层：端点守卫、工具名映射、结果格式化、配置校验。</summary>
public sealed class McpComponentTests
{
    [Theory]
    [InlineData("https://mcp.example.com/sse")]
    [InlineData("http://localhost:3000")]
    [InlineData("http://127.0.0.1:8080/mcp")]
    public void EndpointGuardAcceptsSafeEndpoints(string endpoint)
    {
        var uri = McpEndpointGuard.Validate(endpoint);
        Assert.Equal(new Uri(endpoint).Scheme, uri.Scheme);
    }

    [Theory]
    [InlineData("https://user:pass@mcp.example.com", "用户信息")]
    [InlineData("http://mcp.example.com", "明文 http")]
    [InlineData("https://metadata.google.internal", "元数据主机")]
    [InlineData("https://metadata", "元数据主机")]
    [InlineData("https://0.0.0.0:8080", "不可路由地址")]
    [InlineData("https://224.0.0.1", "组播地址")]
    [InlineData("https://[::]", "IPv6 任意地址")]
    [InlineData("https://10.0.0.5/sse", "私网 10/8")]
    [InlineData("https://172.16.0.1/sse", "私网 172.16/12")]
    [InlineData("https://192.168.1.1/sse", "私网 192.168/16")]
    [InlineData("https://169.254.169.254/sse", "链路本地元数据")]
    [InlineData("ftp://mcp.example.com", "非 http")]
    [InlineData("not-a-url", "非法地址")]
    public void EndpointGuardRejectsUnsafeEndpoints(string endpoint, string reason)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => McpEndpointGuard.Validate(endpoint));
        Assert.False(string.IsNullOrWhiteSpace(exception.Message), reason);
    }

    [Fact]
    public void ToolNameIsPrefixedAndSanitized()
    {
        Assert.Equal("mcp_demo_read-file", McpToolName.Qualify("demo", "read-file"));
        Assert.Equal("mcp_srv_a_b_c", McpToolName.Qualify("srv", "a/b:c"));
        Assert.Equal("mcp_server_tool", McpToolName.Qualify("  ", "  "));
        Assert.DoesNotContain(
            McpToolName.Qualify("Srv", "Tool"),
            char.IsUpper);
    }

    [Fact]
    public void LongToolNameIsTruncatedWithStableHash()
    {
        var server = new string('s', 40);
        var tool = new string('t', 60);

        var first = McpToolName.Qualify(server, tool);
        var second = McpToolName.Qualify(server, tool);

        Assert.Equal(64, first.Length);
        Assert.Equal(first, second);
        Assert.Matches("_[0-9a-f]{8}$", first);
    }

    [Fact]
    public void ResultFormatterExtractsTextContent()
    {
        using var document = JsonDocument.Parse(
            """
            {"content":[{"type":"text","text":"line-1"},{"type":"text","text":"line-2"}]}
            """);

        var text = McpResultFormatter.Format(document.RootElement.Clone(), 1000);

        Assert.Contains("line-1", text, StringComparison.Ordinal);
        Assert.Contains("line-2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"content\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultFormatterOmitsBinaryAndMarksErrors()
    {
        using var document = JsonDocument.Parse(
            """
            {"isError":true,"content":[{"type":"image","data":"AAA"},{"type":"text","text":"boom"}]}
            """);

        var text = McpResultFormatter.Format(document.RootElement.Clone(), 1000);

        Assert.StartsWith("MCP tool error:", text, StringComparison.Ordinal);
        Assert.Contains("[image content omitted]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AAA", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// 实测 SDK 会在两条路径上给出两种方言：单块成功结果是被<b>反射</b>序列化的内容块
    /// （<c>$type</c> + <c>Text</c>），多块/错误结果用协议字段名（<c>content</c> + <c>text</c>）。
    /// 任何一种没认出来，模型收到的就是一坨协议 JSON。
    /// </summary>
    [Fact]
    public void ResultFormatterUnwrapsReflectedTextBlock()
    {
        using var document = JsonDocument.Parse(
            """
            {"$type":"text","Text":"echo:hello","Annotations":null,"AdditionalProperties":null}
            """);

        var text = McpResultFormatter.Format(document.RootElement.Clone(), 1000);

        Assert.Equal("echo:hello", text);
    }

    [Fact]
    public void ResultFormatterHandlesPascalCaseCallToolResult()
    {
        using var document = JsonDocument.Parse(
            """
            {"$type":"call_tool_result","Content":[{"$type":"text","Text":"boom"}],"IsError":true}
            """);

        var text = McpResultFormatter.Format(document.RootElement.Clone(), 1000);

        Assert.Equal("MCP tool error:\nboom", text);
    }

    [Fact]
    public void ResultFormatterJoinsBlockArrays()
    {
        using var document = JsonDocument.Parse(
            """
            [{"$type":"text","Text":"line-1"},{"$type":"image","Data":"AAA"},{"type":"text","text":"line-2"}]
            """);

        var text = McpResultFormatter.Format(document.RootElement.Clone(), 1000);

        Assert.Equal("line-1\n[image content omitted]\nline-2", text);
        Assert.DoesNotContain("AAA", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultFormatterKeepsStructuredContentAndTruncates()
    {
        using var document = JsonDocument.Parse(
            """
            {"content":[{"type":"text","text":"ok"}],"structuredContent":{"rows":3}}
            """);

        var text = McpResultFormatter.Format(document.RootElement.Clone(), 1000);
        Assert.Contains("Structured content:", text, StringComparison.Ordinal);
        Assert.Contains("\"rows\":3", text, StringComparison.Ordinal);

        var truncated = McpResultFormatter.Format(new string('x', 5000), 100);
        Assert.Equal(101, truncated.Length);
        Assert.EndsWith("…", truncated, StringComparison.Ordinal);

        Assert.Equal("(empty result)", McpResultFormatter.Format(null, 100));
    }

    [Fact]
    public async Task SettingsRoundTripNormalizesAndKeepsNoSecrets()
    {
        using var directory = new TempDirectory();
        using var settings = new FileAiMcpSettingsService(new AiModuleOptions { DataRoot = directory.Path });

        await settings.SaveAsync(
            [
                new AiMcpServerConfig(
                    "files", "Files", AiMcpTransport.Stdio, "npx",
                    ["-y", "@modelcontextprotocol/server-filesystem"],
                    directory.Path, string.Empty, Enabled: true),
                new AiMcpServerConfig(
                    "remote", "Remote", AiMcpTransport.Http, string.Empty, [], string.Empty,
                    "https://mcp.example.com/mcp", Enabled: false),
            ],
            CancellationToken.None);

        using var reloaded = new FileAiMcpSettingsService(new AiModuleOptions { DataRoot = directory.Path });
        Assert.Equal(["files", "remote"], reloaded.Current.Select(item => item.Id));
        Assert.Equal("https://mcp.example.com/mcp", reloaded.Current[1].Endpoint);
        Assert.Equal(string.Empty, reloaded.Current[1].Command);

        var json = await File.ReadAllTextAsync(settings.FilePath);
        Assert.DoesNotContain("Authorization", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("apiKey", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SettingsRejectsInvalidConfigurations()
    {
        using var directory = new TempDirectory();
        using var settings = new FileAiMcpSettingsService(new AiModuleOptions { DataRoot = directory.Path });

        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SaveAsync(
            [
                Server("dup"),
                Server("dup"),
            ],
            CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SaveAsync(
            [Server("bad id"),],
            CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SaveAsync(
            [Server("-lead"),],
            CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SaveAsync(
            [Server(new string('a', 33)),],
            CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SaveAsync(
            [new AiMcpServerConfig("nocmd", "NoCmd", AiMcpTransport.Stdio, " ", [], string.Empty, string.Empty, true),],
            CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SaveAsync(
            [new AiMcpServerConfig("nl", "NL", AiMcpTransport.Stdio, "cmd\nrd", [], string.Empty, string.Empty, true),],
            CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(() => settings.SaveAsync(
            [new AiMcpServerConfig("plain", "Plain", AiMcpTransport.Http, string.Empty, [], string.Empty, "http://mcp.example.com", true),],
            CancellationToken.None));

        var tooMany = Enumerable.Range(0, 33).Select(index => Server("s" + index)).ToList();
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => settings.SaveAsync(tooMany, CancellationToken.None));
    }

    [Fact]
    public async Task SettingsIgnoresCorruptFile()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "mcp.json");
        Directory.CreateDirectory(directory.Path);
        await File.WriteAllTextAsync(path, "{ broken");

        using var settings = new FileAiMcpSettingsService(new AiModuleOptions { DataRoot = directory.Path });

        Assert.Empty(settings.Current);
    }

    private static AiMcpServerConfig Server(string id) =>
        new(id, id, AiMcpTransport.Stdio, "cmd", [], string.Empty, string.Empty, Enabled: true);
}

/// <summary>
/// M4 运行时服务：双审批、拒绝不连接、配置变更重授权，以及两个结构性回归
/// （状态查询不得触发启动、审批挂起不得阻塞状态查询）。
/// </summary>
public sealed class McpServiceTests
{
    [Fact]
    public async Task DeniedLaunchDoesNotConnect()
    {
        var factory = new FakeConnectionFactory();
        var settings = new FakeSettings(Server("demo"));
        await using var service = CreateService(settings, factory, new DenyAllApprovalPrompt());

        var functions = await service.GetFunctionsAsync(CancellationToken.None);
        var statuses = await service.GetStatusAsync(CancellationToken.None);

        Assert.Empty(functions);
        Assert.Equal(0, factory.ConnectCount);
        var status = Assert.Single(statuses);
        Assert.Equal(AiMcpServerState.Failed, status.State);
        Assert.Equal("启动未获批准。", status.Error);
    }

    [Fact]
    public async Task AllowedLaunchExposesPrefixedTools()
    {
        var factory = new FakeConnectionFactory();
        var settings = new FakeSettings(Server("demo"));
        var prompt = new RecordingPrompt(AiApprovalDecision.Allowed);
        await using var service = CreateService(settings, factory, prompt);

        var functions = await service.GetFunctionsAsync(CancellationToken.None);

        var function = Assert.Single(functions);
        Assert.Equal("mcp_demo_echo", function.Name);
        Assert.Single(prompt.Requests);
        Assert.Equal(AiMcpServerState.Ready,
            Assert.Single(await service.GetStatusAsync(CancellationToken.None)).State);
    }

    [Fact]
    public async Task ConfigChangeForcesNewApproval()
    {
        var factory = new FakeConnectionFactory();
        var settings = new FakeSettings(Server("demo"));
        var prompt = new RecordingPrompt(AiApprovalDecision.Allowed);
        await using var service = CreateService(settings, factory, prompt);

        await service.GetFunctionsAsync(CancellationToken.None);
        settings.Replace(Server("demo", command: "other-cmd"));
        await service.GetFunctionsAsync(CancellationToken.None);

        Assert.Equal(2, prompt.Requests.Count);
        Assert.NotEqual(prompt.Requests[0].ToolName, prompt.Requests[1].ToolName);
        Assert.Equal(2, factory.ConnectCount);
    }

    /// <summary>
    /// §6.1：<c>GetEnabledToolsAsync</c> 是给 UI 查状态用的，不能顺手拉起服务器——
    /// 否则用户只是打开面板就会看到启动审批弹窗。
    /// </summary>
    [Fact]
    public async Task EnabledToolsQueryDoesNotStartServers()
    {
        var factory = new FakeConnectionFactory();
        var settings = new FakeSettings(Server("demo"));
        var prompt = new RecordingPrompt(AiApprovalDecision.Allowed);
        await using var service = CreateService(settings, factory, prompt);

        var tools = await service.GetEnabledToolsAsync(CancellationToken.None);

        Assert.Empty(tools);
        Assert.Empty(prompt.Requests);
        Assert.Equal(0, factory.ConnectCount);
    }

    /// <summary>
    /// §6.2：审批对话框可能挂很久，状态查询不能被它堵住（否则 UI 线程一查就卡死）。
    /// </summary>
    [Fact]
    public async Task StatusQueryIsNotBlockedByPendingApproval()
    {
        var factory = new FakeConnectionFactory();
        var settings = new FakeSettings(Server("demo"));
        var prompt = new BlockingPrompt();
        await using var service = CreateService(settings, factory, prompt);

        using var launchCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var launching = service.GetFunctionsAsync(launchCancellation.Token);
        await prompt.WaitUntilRequestedAsync();

        var statusTask = service.GetStatusAsync(CancellationToken.None);
        var completed = await Task.WhenAny(statusTask, Task.Delay(TimeSpan.FromSeconds(2)));

        // 先收尾再断言：旧实现会因为状态查询被同一把锁挡住而不返回，
        // 若先断言就会把测试进程挂在 DisposeAsync 上。
        prompt.Release();
        await launchCancellation.CancelAsync();
        try
        {
            await launching;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Same(statusTask, completed);
        await statusTask;
    }

    [Fact]
    public async Task DeniedToolCallReturnsRefusalText()
    {
        var gate = new ApprovalGate(new DenyAllApprovalPrompt());
        var function = new ApprovedMcpFunction(
            EchoFunction(),
            "mcp_demo_echo",
            Server("demo"),
            AiMcpService.Fingerprint(Server("demo")),
            gate,
            NullLogger<AiMcpService>.Instance,
            maxResultChars: 1000);

        var result = await function.InvokeAsync(
            new AIFunctionArguments { ["query"] = "hello" },
            CancellationToken.None);

        Assert.Equal("The user denied this MCP tool call.", result);
    }

    private static AIFunction EchoFunction() =>
        AIFunctionFactory.Create((string query) => "echo:" + query, "echo", "Echo input");

    private static AiMcpService CreateService(
        IAiMcpSettingsService settings,
        IMcpConnectionFactory factory,
        IAiApprovalPrompt prompt) =>
        new(
            settings,
            new ApprovalGate(prompt),
            factory,
            new AiModuleOptions { McpConnectTimeout = TimeSpan.FromSeconds(2) },
            NullLogger<AiMcpService>.Instance);

    private static AiMcpServerConfig Server(string id, string command = "cmd") =>
        new(id, id, AiMcpTransport.Stdio, command, ["--flag"], string.Empty, string.Empty, Enabled: true);

    private sealed class FakeSettings(params AiMcpServerConfig[] servers) : IAiMcpSettingsService
    {
        public string FilePath => "memory";

        public IReadOnlyList<AiMcpServerConfig> Current { get; private set; } = servers;

        public event EventHandler? Changed;

        public void Replace(params AiMcpServerConfig[] next)
        {
            Current = next;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public Task SaveAsync(IReadOnlyList<AiMcpServerConfig> next, CancellationToken cancellationToken)
        {
            Replace([.. next]);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeConnectionFactory : IMcpConnectionFactory
    {
        public int ConnectCount { get; private set; }

        public Task<IMcpConnection> ConnectAsync(
            AiMcpServerConfig server,
            CancellationToken cancellationToken)
        {
            ConnectCount++;
            return Task.FromResult<IMcpConnection>(new FakeConnection());
        }
    }

    private sealed class FakeConnection : IMcpConnection
    {
        public IReadOnlyList<McpConnectionTool> Tools { get; } =
        [
            new McpConnectionTool(EchoFunction(), "echo", "Echo input", ReadOnly: false),
        ];

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private class RecordingPrompt(AiApprovalDecision decision) : IAiApprovalPrompt
    {
        public List<AiApprovalRequest> Requests { get; } = [];

        public virtual Task<AiApprovalDecision> RequestAsync(
            AiApprovalRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(decision);
        }
    }

    private sealed class BlockingPrompt : RecordingPrompt
    {
        private readonly TaskCompletionSource _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<AiApprovalDecision> _decision =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public BlockingPrompt()
            : base(AiApprovalDecision.Allowed)
        {
        }

        public Task WaitUntilRequestedAsync() => _started.Task;

        public void Release() => _decision.TrySetResult(AiApprovalDecision.Allowed);

        public override async Task<AiApprovalDecision> RequestAsync(
            AiApprovalRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            _started.TrySetResult();
            return await _decision.Task.WaitAsync(cancellationToken);
        }
    }
}
