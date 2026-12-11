using LINQPad;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 语言下拉的四种模式必须"同一段代码都能跑"：切换模式只改变包装方式，不能把原本能求值的代码
/// 弄成 CS0201。真实故障现场是 samples/00-hello.linq（声明 Expression，内容是一行拼接表达式），
/// 用户切到 Statement(s) 后一运行就红，切回 Expression 也红——因为旧实现看到结尾分号就判"不是表达式"。
/// </summary>
public sealed class LanguageModeTests
{
    private const string HelloExpression = "\"Hello, \" + Environment.UserName + \"! \" + (1 + 1)";

    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    [InlineData(QueryKind.Program)]
    public async Task TrailingSemicolonStillEvaluatesAsExpression(QueryKind kind)
    {
        var compiled = await CompileAsync(kind, HelloExpression + ";");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.NotNull(compiled.Query);
        Assert.True(compiled.Query.AutoDumpResult, "表达式结果要被自动输出，否则用户只看到「运行成功」却没有任何值。");

        var output = await RunAsync(compiled.Query);
        Assert.Contains("Hello, ", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    [InlineData(QueryKind.Program)]
    public async Task BareExpressionWithoutSemicolonAlsoRuns(QueryKind kind)
    {
        var compiled = await CompileAsync(kind, HelloExpression);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.NotNull(compiled.Query);
        Assert.True(compiled.Query.AutoDumpResult);
    }

    /// <summary>
    /// 调用表达式不带分号时是「想要值」而不是「执行一下」：<c>Enumerable.Range(1, 3).Sum()</c>
    /// 必须返回 6。判定里不能因为"调用本身可作语句"就把它踢回语句路径（那会缺分号报 CS1002）。
    /// </summary>
    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    [InlineData(QueryKind.Program)]
    public async Task MethodCallWithoutSemicolonReturnsValue(QueryKind kind)
    {
        var compiled = await CompileAsync(kind, "Enumerable.Range(1, 3).Sum()");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.True(compiled.Query!.AutoDumpResult);

        var output = await RunAsync(compiled.Query);
        Assert.Contains("6", output, StringComparison.Ordinal);
    }

    /// <summary>
    /// 调用表达式本身可作语句，不能包成 <c>return (x.Dump());</c>——void 无法返回。
    /// 这条守住"改表达式判定时顺手把 Dump 风格代码弄坏"的回归。
    /// </summary>
    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    [InlineData(QueryKind.Program)]
    public async Task DumpCallKeepsStatementPath(QueryKind kind)
    {
        var compiled = await CompileAsync(kind, "var sum = 0;\nforeach (var n in new[] { 1, 2, 3 }) sum += n;\nsum.Dump();");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));

        var output = await RunAsync(compiled.Query!);
        Assert.Contains("6", output, StringComparison.Ordinal);
    }

    /// <summary>赋值/自增也是语句式表达式，保持原语句语义（不返回、不重复输出）。</summary>
    [Fact]
    public async Task AssignmentExpressionStaysStatement()
    {
        var compiled = await CompileAsync(QueryKind.Expression, "var total = 1;\ntotal += 41;\ntotal.Dump();");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        Assert.Contains("42", output, StringComparison.Ordinal);
    }

    /// <summary>
    /// 裸表达式语句后接普通语句（如先拼字符串再 Console.WriteLine）在三种模式下都必须能跑：
    /// 语句路径会把非法作语句的表达式改写成 .Dump()。
    /// </summary>
    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    [InlineData(QueryKind.Program)]
    public async Task BareExpressionBeforeStatementsStillRuns(QueryKind kind)
    {
        var compiled = await CompileAsync(
            kind,
            HelloExpression + ";\nConsole.WriteLine(\"hello world\");");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        Assert.Contains("Hello, ", output, StringComparison.Ordinal);
        Assert.Contains("hello world", output, StringComparison.Ordinal);
    }

    /// <summary>ValueTask&lt;T&gt; 是结构体，自动输出必须等它完成并取 Result，而不是把装箱对象打出来。</summary>
    [Fact]
    public async Task ValueTaskResultIsAutoDumped()
    {
        var compiled = await CompileAsync(QueryKind.Expression, "new ValueTask<int>(42)");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        Assert.Contains("42", output, StringComparison.Ordinal);
        Assert.DoesNotContain("ValueTask", output, StringComparison.Ordinal);
    }

    /// <summary>切到 Program 模式时补出来的 Main 骨架必须真的能编译运行，不能只是编辑器里好看。</summary>
    [Fact]
    public async Task EmptyMainSkeletonRuns()
    {
        var compiled = await CompileAsync(QueryKind.Program, "void Main()\n{\n    \n}\n");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        await RunAsync(compiled.Query!);
    }

    /// <summary>
    /// Program 模式按语法把顶层语句放进 Main，类型声明（含嵌套类）留在类成员位置。
    /// 旧实现遇到语句之后的类型会整体退回顶层程序编译，直接 CS8803。
    /// </summary>
    [Fact]
    public async Task ProgramModeWrapsStatementsIntoMainAndKeepsNestedTypesOutside()
    {
        var code = string.Join(
            Environment.NewLine,
            "var answer = 40 + 2;",
            "class Outer",
            "{",
            "    public class Inner",
            "    {",
            "        public int Value => 7;",
            "    }",
            "}",
            "answer.Dump();",
            "new Outer.Inner().Value.Dump();");

        var compiled = await CompileAsync(QueryKind.Program, code);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        Assert.Contains("42", output, StringComparison.Ordinal);
        Assert.Contains("7", output, StringComparison.Ordinal);
    }

    /// <summary>Program 模式下已有 Main 时，顶层语句也要执行，且按源码顺序排在 Main 之前。</summary>
    [Fact]
    public async Task ProgramModeRunsStatementsTogetherWithUserMain()
    {
        var code = string.Join(
            Environment.NewLine,
            "Console.WriteLine(\"before\");",
            "void Main()",
            "{",
            "    Console.WriteLine(\"inside\");",
            "}");

        var compiled = await CompileAsync(QueryKind.Program, code);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        var before = output.IndexOf("before", StringComparison.Ordinal);
        var inside = output.IndexOf("inside", StringComparison.Ordinal);
        Assert.True(before >= 0 && inside >= 0, output);
        Assert.True(before < inside, output);
    }

    /// <summary>切回 Statement(s)：Main 声明被按语法删掉，方法体照常执行，同文件类型成员照旧提到方法外。</summary>
    [Fact]
    public async Task StatementsModeUnwrapsMainAndKeepsRunning()
    {
        var code = string.Join(
            Environment.NewLine,
            "class Helper",
            "{",
            "    public static int Value => 42;",
            "}",
            "void Main()",
            "{",
            "    Console.WriteLine(Helper.Value);",
            "}");

        var compiled = await CompileAsync(QueryKind.Statements, code);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        Assert.Contains("42", output, StringComparison.Ordinal);
    }

    /// <summary>Expression 模式同样去掉 Main，方法体里的表达式按表达式求值。</summary>
    [Fact]
    public async Task ExpressionModeUnwrapsMainAndEvaluatesBody()
    {
        var compiled = await CompileAsync(QueryKind.Expression, "void Main()\n{\n    1 + 1;\n}");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.True(compiled.Query!.AutoDumpResult);
        var output = await RunAsync(compiled.Query);
        Assert.Contains("2", output, StringComparison.Ordinal);
    }

    /// <summary>删掉 Main 时必须保持行号：否则内联后诊断会指到错误行。</summary>
    [Fact]
    public async Task UnwrappedMainKeepsDiagnosticLineNumbers()
    {
        var code = string.Join(
            Environment.NewLine,
            "void Main()",
            "{",
            "    var ok = 1;",
            "}",
            string.Empty,
            "MissingSymbol();");

        var compiled = await CompileAsync(QueryKind.Statements, code);

        Assert.False(compiled.IsSuccess);
        Assert.Contains(compiled.Diagnostics, diagnostic => diagnostic.Id == "CS0103" && diagnostic.StartLine == 6);
    }

    /// <summary>
    /// LINQPad 的 Statements 模式允许 <c>public static</c> 顶层方法；它必须放进查询类，
    /// 不能留在命名空间外（那会变成非法的顶层成员 CS8803/CS0106）。
    /// </summary>
    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    public async Task AccessModifiedTopLevelMethodRuns(QueryKind kind)
    {
        var code = string.Join(
            Environment.NewLine,
            "Console.WriteLine (RockPaperScissors (\"paper\", \"rock\"));",
            string.Empty,
            "public static string RockPaperScissors (string first, string second)",
            "\t=> (first, second) switch",
            "\t{",
            "\t\t(\"paper\", \"rock\") => \"paper covers rock. Paper wins.\",",
            "\t\t_ => \"tie\",",
            "\t};");

        var compiled = await CompileAsync(kind, code);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        Assert.Contains("paper covers rock", output, StringComparison.Ordinal);
    }

    /// <summary>async/static 是合法的局部函数修饰符，不能据此把它提升成静态类的实例成员（CS0708）。</summary>
    [Fact]
    public async Task AsyncLocalFunctionStaysInsideRun()
    {
        var code = string.Join(
            Environment.NewLine,
            "Enumerable.Range (1, 3).Select (i => Foo (i)).Dump();",
            string.Empty,
            "async Task<int> Foo (int value)",
            "{",
            "    await Task.Yield();",
            "    return value;",
            "}");

        var compiled = await CompileAsync(QueryKind.Statements, code);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        await RunAsync(compiled.Query!);
    }

    /// <summary>
    /// Program 模式的顶层变量是字段（LINQPad 语义），方法要能访问，且初始化器可以引用更早的变量。
    /// 做成 static 字段才能避免实例字段初始化器的 CS0236。
    /// </summary>
    [Fact]
    public async Task ProgramModeTopLevelVariablesAreFieldsVisibleToMethods()
    {
        var code = string.Join(
            Environment.NewLine,
            "int x = 1;",
            "int y = x + 1;",
            "void Main()",
            "{",
            "    (x + y).Dump();",
            "}");

        var compiled = await CompileAsync(QueryKind.Program, code);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        var output = await RunAsync(compiled.Query!);
        Assert.Contains("3", output, StringComparison.Ordinal);
    }

    /// <summary>ref struct 不能作字段：Span 局部变量在 Program 模式下必须留在 Main 内。</summary>
    [Fact]
    public async Task ProgramModeKeepsSpanVariableLocal()
    {
        var compiled = await CompileAsync(
            QueryKind.Program,
            "ReadOnlySpan<char> span = ['a', 'b'];\nspan.Dump();");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        await RunAsync(compiled.Query!);
    }

    /// <summary>只有注释、没有成员和语句的脚本在 Program 模式下也要有可运行的空入口，而不是 CS5001。</summary>
    [Fact]
    public async Task ProgramModeCommentOnlyScriptRuns()
    {
        var compiled = await CompileAsync(QueryKind.Program, "// nothing to run here");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        await RunAsync(compiled.Query!);
    }

    private static async Task<CompileResult> CompileAsync(QueryKind kind, string code)
    {
        var document = QueryDocument.Parse($"<Query Kind=\"{kind}\" />{Environment.NewLine}{Environment.NewLine}{code}");
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));
        return await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);
    }

    /// <summary>
    /// 表达式模式下 <c>x.Dump()</c> 不能再由外层自动输出一次：旧实现把整段包成
    /// <c>ScriptDump.WriteAsync(x.Dump())</c>，Dump 写一条、ScriptDump 又写一条。
    /// </summary>
    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    [InlineData(QueryKind.Program)]
    public async Task DumpWithoutSemicolonEmitsSingleChunk(QueryKind kind)
    {
        var compiled = await CompileAsync(kind, "42.Dump()");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.False(compiled.Query!.AutoDumpResult, "表达式自己已经输出，宿主不能再输出一次。");

        var chunk = Assert.Single(await RunCollectAsync(compiled.Query));
        Assert.Equal("42", chunk.Text);
    }

    /// <summary>
    /// 整段是一个返回 void 的调用（<c>Util.RawHtml(...)</c> 这类工具方法）时，
    /// 表达式模式包成 <c>ScriptDump.WriteAsync(expr)</c> 会 CS1503；编译失败后必须按语句形态重试成功。
    /// </summary>
    [Theory]
    [InlineData(QueryKind.Expression)]
    [InlineData(QueryKind.Statements)]
    public async Task VoidMethodCallWithoutSemicolonFallsBackToStatement(QueryKind kind)
    {
        var compiled = await CompileAsync(kind, "Console.WriteLine(\"void call\")");

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.False(compiled.Query!.AutoDumpResult, "语句形态没有返回值可自动输出。");

        var output = await RunAsync(compiled.Query);
        Assert.Contains("void call", output, StringComparison.Ordinal);
    }

    private static async Task<string> RunAsync(CompiledQuery query) =>
        string.Concat((await RunCollectAsync(query)).Select(chunk => chunk.Text ?? chunk.Html));

    private static async Task<List<ResultChunk>> RunCollectAsync(CompiledQuery query)
    {
        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", query, sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        return sink.Chunks;
    }

    private static string FormatDiagnostics(CompileResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => $"{diagnostic.Id}: {diagnostic.Message}"));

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
