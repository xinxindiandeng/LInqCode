using System.Diagnostics;
using LinqCode.Abstractions.Ai;
using LinqCode.AI;
using LinqCode.AI.Approval;
using LinqCode.AI.Mcp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.AI.Tests;

/// <summary>
/// M4 端到端：真实 SDK 客户端 + 真实子进程 + 真实 stdio 管道。
/// 假服务器在 <c>tests/FakeMcpServer</c>，手写 JSON-RPC、不引用 MCP SDK——
/// 否则「握手成功」只能证明同一个库跟自己一致。
/// </summary>
/// <remarks>
/// 覆盖审计 §8 里此前未经实测的三件事：stdio 握手、启动审批与工具审批的双重闸门、工具结果回传。
/// 拒绝路径不止要看返回值，还要看 <c>--trace</c> 文件——文件存在说明服务器起来了，
/// 文件为空说明那次被拒绝的调用根本没有过管道。
/// </remarks>
public sealed class McpStdioEndToEndTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task FakeServerProcessStartsAndStaysAlive()
    {
        // 前置检查：下面几条端到端失败时，第一个要排除的就是「子进程根本起不来」。
        // 单独断言启动结果 + 退出码 + stderr，否则「一条工具都没拿到」很容易被读成
        // 「MCP 协议不兼容」。Unix 上首次跑 AI.Tests 就是五条同时拿到空工具列表，
        // 而失败信息里一点子进程的线索都没有。
        var executable = FindFakeServer();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            },
        };

        Assert.True(process.Start(), $"子进程启动失败：{executable}");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        await Task.Delay(TimeSpan.FromSeconds(2), timeout.Token);

        if (process.HasExited)
        {
            Assert.Fail(
                $"假服务器启动后立刻退出：exit={process.ExitCode}，"
                + $"stderr={await stderr}，可执行文件={executable}");
        }
    }

    [Fact]
    public async Task LaunchApprovalThenHandshakeExposesPrefixedTools()
    {
        using var directory = new TempDirectory();
        var trace = Path.Combine(directory.Path, "tool-calls.log");
        var prompt = new RecordingPrompt(AiApprovalDecision.Allowed);
        await using var service = CreateService(trace, prompt);
        using var cancellation = new CancellationTokenSource(Timeout);

        var functions = await service.GetFunctionsAsync(cancellation.Token);

        if (functions.Count == 0)
        {
            // 立刻失败（0.04 s，不是 30 s 超时）时，原因留在服务状态里。
            // 不打出来就只剩「工具列表为空」，看不出是启动被拒、管道不通还是握手失败。
            var statuses = await service.GetStatusAsync(cancellation.Token);
            Assert.Fail(
                "没有拿到任何工具。服务器状态："
                + string.Join(
                    " | ",
                    statuses.Select(status =>
                        $"{status.Name}/{status.Transport} state={status.State} error={status.Error}")));
        }

        Assert.Equal(
            ["mcp_fake_add", "mcp_fake_echo", "mcp_fake_fail"],
            functions.Select(function => function.Name).Order(StringComparer.Ordinal));

        var launch = Assert.Single(prompt.Requests);
        Assert.StartsWith("mcp.start.fake.", launch.ToolName, StringComparison.Ordinal);
        Assert.True(launch.IsWrite);
        Assert.Contains("stdio", launch.Summary, StringComparison.Ordinal);
        Assert.Contains("LinqCode.FakeMcpServer", launch.Summary, StringComparison.Ordinal);

        var status = Assert.Single(await service.GetStatusAsync(cancellation.Token));
        Assert.Equal(AiMcpServerState.Ready, status.State);
        Assert.Null(status.Error);
        Assert.Equal(3, status.Tools.Count);

        var echo = status.Tools.Single(tool => tool.Name == "echo");
        Assert.Equal("fake", echo.ServerId);
        Assert.Equal("mcp_fake_echo", echo.QualifiedName);
        // 假服务器给 echo 标了 readOnlyHint：只读标记要能透传，但**不构成免审批依据**（见下个用例）。
        Assert.True(echo.ReadOnly);
    }

    [Fact]
    public async Task ToolCallAsksSecondApprovalAndReturnsServerText()
    {
        using var directory = new TempDirectory();
        var trace = Path.Combine(directory.Path, "tool-calls.log");
        var prompt = new RecordingPrompt(AiApprovalDecision.Allowed);
        await using var service = CreateService(trace, prompt);
        using var cancellation = new CancellationTokenSource(Timeout);
        var functions = await service.GetFunctionsAsync(cancellation.Token);

        var echo = functions.Single(function => function.Name == "mcp_fake_echo");
        var echoed = await echo.InvokeAsync(
            new AIFunctionArguments { ["text"] = "hello" },
            cancellation.Token);

        Assert.Equal("echo:hello", Assert.IsType<string>(echoed));

        // 只读标记照样要审批：两次请求 = 启动 + 这次调用。
        Assert.Equal(2, prompt.Requests.Count);
        var call = prompt.Requests[1];
        Assert.StartsWith("mcp_fake_echo.", call.ToolName, StringComparison.Ordinal);
        Assert.True(call.IsWrite);
        Assert.Contains("hello", call.Summary, StringComparison.Ordinal);

        // 数值参数也要能过管道（字符串化/序列化最容易在这里出错）。
        var add = functions.Single(function => function.Name == "mcp_fake_add");
        var sum = await add.InvokeAsync(
            new AIFunctionArguments { ["a"] = 2, ["b"] = 40 },
            cancellation.Token);
        Assert.Equal("sum:42", Assert.IsType<string>(sum));

        var calls = await File.ReadAllLinesAsync(trace, cancellation.Token);
        Assert.Contains(calls, line => line.StartsWith("echo\t", StringComparison.Ordinal));
        Assert.Contains(calls, line => line.StartsWith("add\t", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeniedToolCallNeverReachesServer()
    {
        using var directory = new TempDirectory();
        var trace = Path.Combine(directory.Path, "tool-calls.log");
        var prompt = new LaunchOnlyPrompt();
        await using var service = CreateService(trace, prompt);
        using var cancellation = new CancellationTokenSource(Timeout);
        var functions = await service.GetFunctionsAsync(cancellation.Token);

        var echo = functions.Single(function => function.Name == "mcp_fake_echo");
        var result = await echo.InvokeAsync(
            new AIFunctionArguments { ["text"] = "should-not-arrive" },
            cancellation.Token);

        Assert.Equal("The user denied this MCP tool call.", result);
        Assert.Equal(2, prompt.Requests.Count);

        Assert.True(File.Exists(trace), "假服务器应当已经启动并清空了 trace 文件。");
        Assert.Empty(await File.ReadAllLinesAsync(trace, cancellation.Token));
    }

    [Fact]
    public async Task ToolLevelErrorIsReportedWithPrefix()
    {
        using var directory = new TempDirectory();
        var trace = Path.Combine(directory.Path, "tool-calls.log");
        var prompt = new RecordingPrompt(AiApprovalDecision.Allowed);
        await using var service = CreateService(trace, prompt);
        using var cancellation = new CancellationTokenSource(Timeout);
        var functions = await service.GetFunctionsAsync(cancellation.Token);

        var fail = functions.Single(function => function.Name == "mcp_fake_fail");
        var result = await fail.InvokeAsync(new AIFunctionArguments(), cancellation.Token);

        var text = Assert.IsType<string>(result);
        Assert.Contains("boom from fake server", text, StringComparison.Ordinal);
        Assert.StartsWith("MCP tool error:", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnabledToolsQueryReflectsLiveConnectionWithoutRestarting()
    {
        using var directory = new TempDirectory();
        var trace = Path.Combine(directory.Path, "tool-calls.log");
        var prompt = new RecordingPrompt(AiApprovalDecision.Allowed);
        await using var service = CreateService(trace, prompt);
        using var cancellation = new CancellationTokenSource(Timeout);

        // 连接前查询：纯快照，不能因此弹审批。
        Assert.Empty(await service.GetEnabledToolsAsync(cancellation.Token));
        Assert.Empty(prompt.Requests);

        await service.GetFunctionsAsync(cancellation.Token);
        var tools = await service.GetEnabledToolsAsync(cancellation.Token);

        Assert.Equal(3, tools.Count);
        // 再查一次不应产生新的启动审批。
        Assert.Single(prompt.Requests);
    }

    private static AiMcpService CreateService(string tracePath, IAiApprovalPrompt prompt)
    {
        var executable = FindFakeServer();
        var options = new AiModuleOptions { McpConnectTimeout = TimeSpan.FromSeconds(30) };
        var settings = new FakeSettings(
            new AiMcpServerConfig(
                "fake",
                "Fake MCP",
                AiMcpTransport.Stdio,
                executable,
                ["--trace", tracePath],
                string.Empty,
                string.Empty,
                Enabled: true));
        return new AiMcpService(
            settings,
            new ApprovalGate(prompt),
            new McpSdkConnectionFactory(options, NullLoggerFactory.Instance),
            options,
            NullLogger<AiMcpService>.Instance);
    }

    /// <summary>
    /// 产物目录是 <c>artifacts/bin/&lt;项目&gt;/&lt;配置&gt;/</c>，与 LinqCode.PluginHost.Tests 找辅助进程的方式一致。
    /// Unix 上 apphost 没有 <c>.exe</c> 后缀，按平台取名字，否则 Linux / macOS 上必然找不到。
    /// </summary>
    private static string FindFakeServer()
    {
        var fileName = OperatingSystem.IsWindows() ? "LinqCode.FakeMcpServer.exe" : "LinqCode.FakeMcpServer";
        var current = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var configuration = current.Name;
        while (current is not null &&
               !string.Equals(current.Name, "artifacts", StringComparison.OrdinalIgnoreCase))
        {
            current = current.Parent;
        }

        Assert.NotNull(current);
        var bin = Path.Combine(current!.FullName, "bin");
        var direct = Path.Combine(bin, "LinqCode.FakeMcpServer", configuration, fileName);
        if (File.Exists(direct))
        {
            return direct;
        }

        var discovered = Directory
            .GetFiles(bin, fileName, SearchOption.AllDirectories)
            .FirstOrDefault(path => path.Contains(
                $"{Path.DirectorySeparatorChar}{configuration}{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase))
            ?? Directory.GetFiles(bin, fileName, SearchOption.AllDirectories).FirstOrDefault();
        Assert.NotNull(discovered);
        return discovered!;
    }

    private sealed class FakeSettings(params AiMcpServerConfig[] servers) : IAiMcpSettingsService
    {
        public string FilePath => "memory";

        public IReadOnlyList<AiMcpServerConfig> Current { get; private set; } = servers;

        public event EventHandler? Changed;

        public Task SaveAsync(
            IReadOnlyList<AiMcpServerConfig> next,
            CancellationToken cancellationToken)
        {
            Current = [.. next];
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }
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

    /// <summary>只在启动时放行：用来证明工具级审批是独立的第二道闸门。</summary>
    private sealed class LaunchOnlyPrompt : RecordingPrompt
    {
        public LaunchOnlyPrompt()
            : base(AiApprovalDecision.Denied)
        {
        }

        public override Task<AiApprovalDecision> RequestAsync(
            AiApprovalRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(
                request.ToolName.StartsWith("mcp.start.", StringComparison.Ordinal)
                    ? AiApprovalDecision.Allowed
                    : AiApprovalDecision.Denied);
        }
    }
}
