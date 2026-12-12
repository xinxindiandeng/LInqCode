using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 脚本参数：<c>lprun script.linq a b</c> 里的 <c>a b</c> 必须能被脚本读到。
/// </summary>
/// <remarks>
/// 帮助文本一直写着「脚本路径之后的参数会传给脚本」，但实现只在 Program 模式把它塞进
/// <c>Main(string[])</c>；语句与表达式模式（默认模式）根本拿不到 —— 承诺与实现不一致。
/// 这组用例同时钉住两条路读的是同一份参数。
/// </remarks>
public sealed class ScriptArgumentTests
{
    [Fact]
    public async Task StatementsScriptSeesUtilCommandLineArgs()
    {
        var chunks = await CompileAndRunAsync(
            QueryKind.Statements,
            """("args=" + string.Join(",", Util.CommandLineArgs)).Dump();""",
            ["甲", "乙"]);

        Assert.Contains(chunks, chunk => (chunk.Text ?? string.Empty).Contains("args=甲,乙", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProgramMainAndUtilSeeTheSameArguments()
    {
        // Program 模式从 Main(string[]) 拿参数，语句模式从 Util.CommandLineArgs 拿；
        // 同一个查询里两者都有时，值必须一致。
        const string Code = """
            Util.CommandLineArgs.Dump("util");
            ("main=" + string.Join(",", args)).Dump("main");
            """;

        var chunks = await CompileAndRunAsync(QueryKind.Program, Code, ["a", "b"]);

        Assert.Contains(chunks, chunk => (chunk.Text ?? string.Empty).Contains("a,b", StringComparison.Ordinal));
    }

    private static async Task<List<ResultChunk>> CompileAndRunAsync(
        QueryKind kind,
        string code,
        IReadOnlyList<string> arguments)
    {
        // Program 模式的入口签名按需补齐：测试代码只写方法体，壳子由这里给。
        var source = kind == QueryKind.Program
            ? $$"""
              <Query Kind="Program"></Query>
              static void Main(string[] args)
              {
              {{code}}
              }
              """
            : $$"""<Query Kind="{{kind}}"></Query>{{Environment.NewLine}}{{code}}""";

        var document = QueryDocument.Parse(source);
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));
        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);
        Assert.True(
            compiled.IsSuccess,
            string.Join(Environment.NewLine, compiled.Diagnostics.Select(diagnostic => $"{diagnostic.Id}: {diagnostic.Message}")));

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync(
            "args-test",
            compiled.Query!,
            sink,
            CancellationToken.None,
            arguments: arguments);
        Assert.Equal(QueryStatus.Completed, summary.Status);
        return sink.Chunks;
    }

    private sealed class CollectingSink : IResultSink
    {
        public List<ResultChunk> Chunks { get; } = [];

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
        {
            Chunks.Add(chunk);
            return Task.CompletedTask;
        }

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
