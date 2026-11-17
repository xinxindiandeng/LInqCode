using System.IO;
using System.Text.Json;
using System.Threading.Channels;
using Lp.Abstractions.Debugging;
using Lp.Abstractions.Execution;
using Lp.Core.Queries;
using Lp.Debugger.Dap;
using Lp.Runtime.Compilation;
using Xunit;
using Xunit.Abstractions;

namespace Lp.Debugger.Tests;

/// <summary>
/// 真实调试链路验证：编译查询 → netcoredbg 启动 Lp.Host → 断点命中 → 调用栈/局部变量可用。
/// <para>
/// 这是**显式开启**的集成测试：它要求宿主能真正跑起一个 netcoredbg（可执行文件存在还不够，
/// 适配器必须能在本机与目标运行时完成握手）。沙箱、受限机器、以及适配器版本不匹配时会失败，
/// 而这种失败与被测代码无关，不该把默认门禁染红。设置 <c>LP_DEBUGGER_INTEGRATION=1</c> 才执行。
/// </para>
/// <para>
/// 协议层（initialize/launch/断点/暂停/继续）的回归由假适配器测试覆盖，默认门禁不依赖外部可执行文件。
/// </para>
/// </summary>
public sealed class NetCoreDbgIntegrationTests
{
    private const string EnableEnvironmentVariable = "LP_DEBUGGER_INTEGRATION";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly ITestOutputHelper _output;

    public NetCoreDbgIntegrationTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task RealAdapterStopsAtBreakpointOfCompiledQuery()
    {
        if (Environment.GetEnvironmentVariable(EnableEnvironmentVariable) != "1")
        {
            return;
        }

        var adapterPath = NetCoreDbgLocator.Resolve();
        if (adapterPath is null)
        {
            _output.WriteLine("未找到 netcoredbg，跳过真实调试链路验证。");
            return;
        }

        var hostPath = Path.Combine(AppContext.BaseDirectory, "Lp.Host.dll");
        if (!File.Exists(hostPath))
        {
            return;
        }

        var directory = Path.Combine(
            Path.GetTempPath(),
            "Lp.Debug.Integration",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var code = string.Join(
            Environment.NewLine,
            "var numbers = new List<int> { 1, 2, 3 };",
            "var total = numbers.Sum();",
            "Console.WriteLine(total);");
        var sourcePath = Path.Combine(directory, "query.linq");
        await File.WriteAllTextAsync(sourcePath, code);

        var document = new QueryDocument(new QueryHeader(), code, hadHeader: false);
        var compiler = new RoslynQueryCompiler(cacheRoot: directory);
        var compile = await compiler.CompileAsync(
                document,
                new CompileOptions
                {
                    QueryDirectory = directory,
                    SourcePath = sourcePath.Replace('\\', '/'),
                    EmitPdb = true,
                    Optimize = false,
                    Recompile = true,
                },
                CancellationToken.None)
            .WaitAsync(Timeout)
            ;

        Assert.True(compile.IsSuccess, string.Join(Environment.NewLine, compile.Diagnostics.Select(d => d.Message)));
        var query = Assert.IsType<CompiledQuery>(compile.Query);
        Assert.NotNull(query.PdbPath);

        var requestPath = Path.Combine(directory, "request.json");
        await File.WriteAllTextAsync(
                requestPath,
                JsonSerializer.Serialize(new
                {
                    queryId = "integration",
                    assemblyPath = query.AssemblyPath,
                    pdbPath = query.PdbPath,
                    entryTypeName = query.EntryTypeName,
                    entryMethodName = query.EntryMethodName,
                    isProgram = query.IsProgram,
                    autoDumpResult = query.AutoDumpResult,
                }))
            ;

        var options = new DebugLaunchOptions
        {
            ProgramPath = hostPath,
            ProgramArguments = ["--debug-run", requestPath],
            WorkingDirectory = directory,
            SourcePath = sourcePath.Replace('\\', '/'),
            AdapterPath = adapterPath,
            // 模拟“点调试先停在第一行”：入口断点为内部实现，不出现在断点结果里。
            RunToLine = query.FirstExecutableLine,
            TimeoutMs = 30000,
        };

        await using var session = new DapDebugSession();
        // 适配器的真实原因几乎只出现在 output 事件里；不打印等于把失败变成哑谜。
        session.Output += (_, args) => _output.WriteLine($"[adapter:{args.Category}] {args.Text}");
        var stops = Channel.CreateUnbounded<DebugStoppedEventArgs>();
        session.Stopped += (_, args) => stops.Writer.TryWrite(args);

        var verified = await session.StartAsync(options, [new BreakpointSpec(2)], CancellationToken.None)
            .WaitAsync(Timeout)
            ;
        Assert.Contains(verified, item => item.Line == 2);

        await stops.Reader.ReadAsync().AsTask().WaitAsync(Timeout);
        Assert.Equal(DebugState.Paused, session.State);
        Assert.Equal(1, session.CurrentLine);

        await session.ContinueAsync(CancellationToken.None).WaitAsync(Timeout);

        await stops.Reader.ReadAsync().AsTask().WaitAsync(Timeout);
        Assert.Equal(DebugState.Paused, session.State);
        Assert.Equal(2, session.CurrentLine);

        var frames = await session.GetStackFramesAsync(session.CurrentThreadId, CancellationToken.None)
            .WaitAsync(Timeout)
            ;
        Assert.Contains(frames, frame => frame.Line == 2);

        var sourceFrame = frames.First(frame => frame.Line == 2);
        var scopes = await session.GetScopesAsync(sourceFrame.Id, CancellationToken.None)
            .WaitAsync(Timeout)
            ;
        Assert.NotEmpty(scopes);

        await session.ContinueAsync(CancellationToken.None).WaitAsync(Timeout);
        await session.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        Assert.Equal(DebugState.Terminated, session.State);
    }
}
