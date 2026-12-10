using System.IO;
using System.Text.Json;
using System.Threading.Channels;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Debugger.Dap;
using LinqCode.Runtime.Compilation;
using Xunit;
using Xunit.Abstractions;

namespace LinqCode.Debugger.Tests;

/// <summary>
/// 真实调试链路验证：编译查询 → netcoredbg 启动 LinqCode.Host → 断点命中 → 调用栈/局部变量可用。
/// <para>
/// 这是**条件启用**的集成测试：它要求宿主能真正跑起一个 netcoredbg（可执行文件存在还不够，
/// 适配器必须能在本机与目标运行时完成握手）。适配器存在就自动执行；
/// 缺失时在发现阶段标为 Skip 并写明原因（见 <see cref="DebuggerIntegrationFactAttribute"/>）——
/// 「没跑」必须出现在报告里，不能混进通过数里。
/// </para>
/// <para>
/// 协议层（initialize/launch/断点/暂停/继续）的回归由假适配器测试覆盖，默认门禁不依赖外部可执行文件。
/// </para>
/// </summary>
public sealed class NetCoreDbgIntegrationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly ITestOutputHelper _output;

    public NetCoreDbgIntegrationTests(ITestOutputHelper output) => _output = output;

    [DebuggerIntegrationFact]
    public async Task RealAdapterStopsAtBreakpointOfCompiledQuery()
    {
        var adapterPath = NetCoreDbgLocator.Resolve() ?? throw new InvalidOperationException("未找到 netcoredbg 适配器。");
        var hostPath = Path.Combine(AppContext.BaseDirectory, "LinqCode.Host.dll");

        var directory = Path.Combine(
            Path.GetTempPath(),
            "LinqCode.Debug.Integration",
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

    /// <summary>
    /// 真实适配器的异常中断验收：先停在断点上，运行期打开「首次机会异常」再继续，
    /// 适配器必须回 <c>reason = "exception"</c> 并给出异常类型与消息。
    /// <para>
    /// 这条用例同时守住两个只有真实适配器才暴露的事实：过滤器名必须是 netcoredbg 声明的
    /// <c>all</c> / <c>user-unhandled</c>（写错不报错、只是不停），以及 stopped 事件本身不带
    /// description、必须补问 <c>exceptionInfo</c>。
    /// </para>
    /// </summary>
    [DebuggerIntegrationFact]
    public async Task RealAdapterStopsOnThrownException()
    {
        var adapterPath = NetCoreDbgLocator.Resolve() ?? throw new InvalidOperationException("未找到 netcoredbg 适配器。");
        var hostPath = Path.Combine(AppContext.BaseDirectory, "LinqCode.Host.dll");

        var directory = Path.Combine(
            Path.GetTempPath(),
            "LinqCode.Debug.Integration",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        // 第 2 行必然抛 DivideByZeroException，且查询内部没有 catch —— 一路逃到宿主的顶层。
        var code = string.Join(
            Environment.NewLine,
            "var divisor = 0;",
            "var boom = 6 / divisor;",
            "Console.WriteLine(boom);");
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
            .WaitAsync(Timeout);

        Assert.True(compile.IsSuccess, string.Join(Environment.NewLine, compile.Diagnostics.Select(d => d.Message)));
        var query = Assert.IsType<CompiledQuery>(compile.Query);

        var requestPath = Path.Combine(directory, "request.json");
        await File.WriteAllTextAsync(
            requestPath,
            JsonSerializer.Serialize(new
            {
                queryId = "integration-exception",
                assemblyPath = query.AssemblyPath,
                pdbPath = query.PdbPath,
                entryTypeName = query.EntryTypeName,
                entryMethodName = query.EntryMethodName,
                isProgram = query.IsProgram,
                autoDumpResult = query.AutoDumpResult,
            }));

        var options = new DebugLaunchOptions
        {
            ProgramPath = hostPath,
            ProgramArguments = ["--debug-run", requestPath],
            WorkingDirectory = directory,
            SourcePath = sourcePath.Replace('\\', '/'),
            AdapterPath = adapterPath,
            TimeoutMs = 30000,
        };

        await using var session = new DapDebugSession();
        session.Output += (_, args) => _output.WriteLine($"[adapter:{args.Category}] {args.Text}");
        var stops = Channel.CreateUnbounded<DebugStoppedEventArgs>();
        session.Stopped += (_, args) => stops.Writer.TryWrite(args);

        // 先在首行下断点：否则查询会在 configurationDone 之前跑完，握手直接失败。
        await session.StartAsync(options, [new BreakpointSpec(1)], CancellationToken.None)
            .WaitAsync(Timeout);
        await stops.Reader.ReadAsync().AsTask().WaitAsync(Timeout);

        // 运行期打开「首次机会异常中断」，再继续执行。
        await session.SetExceptionBreakpointsAsync(new DebugExceptionOptions(BreakOnThrow: true), CancellationToken.None)
            .WaitAsync(Timeout);
        await session.ContinueAsync(CancellationToken.None).WaitAsync(Timeout);

        var stopped = await stops.Reader.ReadAsync().AsTask().WaitAsync(Timeout);
        _output.WriteLine(
            $"exception stop: reason={stopped.Reason}, line={session.CurrentLine}, desc={stopped.Description}");

        Assert.True(stopped.IsException, $"期望 reason=exception，实际 {stopped.Reason}");
        Assert.Equal(2, session.CurrentLine);
        Assert.NotNull(stopped.Description);
        Assert.Contains("DivideByZero", stopped.Description, StringComparison.Ordinal);

        await session.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }

    /// <summary>
    /// 真实适配器的能力协商验收（G2）：netcoredbg 的 <c>initialize</c> 不声明
    /// <c>supportsGotoTargetsRequest</c>，因此「设置下一语句」必须**在不发请求的情况下**
    /// 返回 <see cref="DebugSetNextStatementResult.Moved"/> = false。
    /// <para>
    /// 【为什么值得一条真机用例】这条结论是「不实现该功能」的全部依据。它依赖适配器的具体实现，
    /// 假适配器只能验证我们的解析代码；换一个 netcoredbg 版本后若真的支持了 goto，这条用例会先红，
    /// 提醒我们把置灰改成可用——而不是让一个过时的「不支持」注释骗后来的人。
    /// </para>
    /// </summary>
    [DebuggerIntegrationFact]
    public async Task RealAdapterReportsNoSetNextStatementCapability()
    {
        var adapterPath = NetCoreDbgLocator.Resolve() ?? throw new InvalidOperationException("未找到 netcoredbg 适配器。");
        var hostPath = Path.Combine(AppContext.BaseDirectory, "LinqCode.Host.dll");

        var directory = Path.Combine(
            Path.GetTempPath(),
            "LinqCode.Debug.Integration",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var code = string.Join(
            Environment.NewLine,
            "var first = 1;",
            "var second = first + 1;",
            "Console.WriteLine(second);");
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
            .WaitAsync(Timeout);
        Assert.True(compile.IsSuccess, string.Join(Environment.NewLine, compile.Diagnostics.Select(d => d.Message)));
        var query = Assert.IsType<CompiledQuery>(compile.Query);

        var requestPath = Path.Combine(directory, "request.json");
        await File.WriteAllTextAsync(
            requestPath,
            JsonSerializer.Serialize(new
            {
                queryId = "integration-goto",
                assemblyPath = query.AssemblyPath,
                pdbPath = query.PdbPath,
                entryTypeName = query.EntryTypeName,
                entryMethodName = query.EntryMethodName,
                isProgram = query.IsProgram,
                autoDumpResult = query.AutoDumpResult,
            }));

        var options = new DebugLaunchOptions
        {
            ProgramPath = hostPath,
            ProgramArguments = ["--debug-run", requestPath],
            WorkingDirectory = directory,
            SourcePath = sourcePath.Replace('\\', '/'),
            AdapterPath = adapterPath,
            TimeoutMs = 30000,
        };

        await using var session = new DapDebugSession();
        session.Output += (_, args) => _output.WriteLine($"[adapter:{args.Category}] {args.Text}");
        var stops = Channel.CreateUnbounded<DebugStoppedEventArgs>();
        session.Stopped += (_, args) => stops.Writer.TryWrite(args);

        await session.StartAsync(options, [new BreakpointSpec(1)], CancellationToken.None)
            .WaitAsync(Timeout);
        await stops.Reader.ReadAsync().AsTask().WaitAsync(Timeout);
        var lineBefore = session.CurrentLine;

        _output.WriteLine(
            $"capabilities: setNextStatement={session.Capabilities.SupportsSetNextStatement}");

        Assert.False(
            session.Capabilities.SupportsSetNextStatement,
            "适配器声明了 supportsGotoTargetsRequest：请把「设置下一语句」从置灰改为可用。");

        var result = await session.SetNextStatementAsync(3, CancellationToken.None).WaitAsync(Timeout);
        _output.WriteLine($"set-next-statement: moved={result.Moved}, reason={result.Reason}");

        Assert.False(result.Moved);
        Assert.Equal(DebugMessages.SetNextStatementUnsupported, result.Reason);
        // 一次不支持的操作不能改动暂停态。
        Assert.Equal(DebugState.Paused, session.State);
        Assert.Equal(lineBefore, session.CurrentLine);

        await session.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }
}

/// <summary>
/// 真实 netcoredbg 集成测试的开关：默认「本机具备条件就跑」，缺条件时在**发现阶段**标为 Skipped。
/// </summary>
/// <remarks>
/// 【为什么不再要求显式开启】旧行为是必须设置 <c>LINQCODE_DEBUGGER_INTEGRATION=1</c> 才执行，
/// 于是默认门禁那句「全绿」里从来不包含真机调试 —— 适配器坏了、协议退化了都看不出来。
/// 现在适配器存在就自动跑；缺失仍是可见的 Skip（测试报告里明确写出原因），不是一条假绿。
/// <para>
/// 想临时排除它：<c>LINQCODE_DEBUGGER_INTEGRATION=0</c>。CI 上三平台都没装 netcoredbg，
/// 因此那边照旧是 Skip —— 真机验证由本地或带调试器的流水线承担。
/// </para>
/// <para>xUnit 2.x 没有运行期动态跳过，只能在 <see cref="FactAttribute.Skip"/> 上做判断。</para>
/// </remarks>
internal sealed class DebuggerIntegrationFactAttribute : FactAttribute
{
    private const string EnableEnvironmentVariable = "LINQCODE_DEBUGGER_INTEGRATION";

    public DebuggerIntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnableEnvironmentVariable) == "0")
        {
            Skip = $"已用 {EnableEnvironmentVariable}=0 关闭真实调试集成测试";
            return;
        }

        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "LinqCode.Host.dll")))
        {
            Skip = "测试输出里没有 LinqCode.Host.dll（先构建解决方案）";
            return;
        }

        if (NetCoreDbgLocator.Resolve() is null)
        {
            Skip = "未找到 netcoredbg 适配器（集成测试需要真实调试器）";
        }
    }
}
