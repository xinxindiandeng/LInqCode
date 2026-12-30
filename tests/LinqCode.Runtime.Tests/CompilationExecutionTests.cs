using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using LinqCode.Runtime.Inspection;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class CompilationExecutionTests
{
    [Fact]
    public async Task ExpressionQueryCompilesAndRuns()
    {
        var document = QueryDocument.Parse("1 + 1");
        var compiler = CreateCompiler();

        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.NotNull(compiled.Query);

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", compiled.Query, sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        Assert.Contains(sink.Chunks, chunk => chunk.Text?.Contains('2') == true || chunk.Html?.Contains('2') == true);
    }

    [Fact]
    public async Task AsyncProgramMainAwaitsContinuation()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Program" />

            async System.Threading.Tasks.Task Main()
            {
                System.Console.WriteLine("before-await");
                await System.Threading.Tasks.Task.Yield();
                System.Console.WriteLine("after-await");
            }
            """);
        var compiler = CreateCompiler();

        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.NotNull(compiled.Query);

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", compiled.Query, sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        var text = string.Concat(sink.Chunks.Select(chunk => chunk.Text));
        Assert.Contains("before-await", text, StringComparison.Ordinal);
        Assert.Contains("after-await", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecondCompileUsesCache()
    {
        var document = QueryDocument.Parse("Enumerable.Range(1, 3).Sum()");
        var compiler = CreateCompiler();
        var options = new CompileOptions { QueryDirectory = Path.GetTempPath() };

        var first = await compiler.CompileAsync(document, options, CancellationToken.None);
        var second = await compiler.CompileAsync(document, options, CancellationToken.None);

        Assert.True(first.IsSuccess, FormatDiagnostics(first));
        Assert.True(second.IsSuccess, FormatDiagnostics(second));
        Assert.True(second.FromCache);
    }

    [Fact]
    public async Task RecompileSucceedsWhilePreviousAssemblyIsLoaded()
    {
        var document = QueryDocument.Parse("1 + 1");
        var compiler = CreateCompiler();
        var options = new CompileOptions { QueryDirectory = Path.GetTempPath() };

        var first = await compiler.CompileAsync(document, options, CancellationToken.None);
        Assert.True(first.IsSuccess, FormatDiagnostics(first));
        var assemblyPath = Assert.IsType<CompiledQuery>(first.Query).AssemblyPath;

        // 产物被加载后会被映射进地址空间：Windows 上再覆盖同一路径会 ERROR_ACCESS_DENIED。
        // 另一个进程同时运行同一脚本、后到者重编覆盖时就是这条路径（审计 P1-1）。
        var context = new System.Runtime.Loader.AssemblyLoadContext("recompile-loaded", isCollectible: true);
        try
        {
            context.LoadFromAssemblyPath(assemblyPath);

            var second = await compiler.CompileAsync(
                document,
                options with { Recompile = true },
                CancellationToken.None);

            Assert.True(second.IsSuccess, FormatDiagnostics(second));
            Assert.Equal(assemblyPath, Assert.IsType<CompiledQuery>(second.Query).AssemblyPath);
            Assert.True(new FileInfo(assemblyPath).Length > 0);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public async Task EmittedPdbNameMatchesAssemblyDebugDirectory()
    {
        var document = QueryDocument.Parse("1 + 1");
        var outputDirectory = Path.Combine(
            Path.GetTempPath(),
            "LpPdbTest",
            Guid.NewGuid().ToString("N"));
        try
        {
            var compiled = await CreateCompiler().CompileAsync(
                document,
                new CompileOptions
                {
                    QueryDirectory = Path.GetTempPath(),
                    OutputDirectory = outputDirectory,
                    EmitPdb = true,
                    Recompile = true,
                },
                CancellationToken.None);

            Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
            var query = Assert.IsType<CompiledQuery>(compiled.Query);
            Assert.NotNull(query.PdbPath);

            using var stream = File.OpenRead(query.AssemblyPath);
            using var reader = new System.Reflection.PortableExecutable.PEReader(stream);
            var entry = reader
                .ReadDebugDirectory()
                .Single(entry => entry.Type == System.Reflection.PortableExecutable.DebugDirectoryEntryType.CodeView);
            var codeView = reader.ReadCodeViewDebugDirectoryData(entry);

            Assert.Equal(Path.GetFileName(query.PdbPath), Path.GetFileName(codeView.Path));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CompileErrorReturnsDiagnostics()
    {
        var document = QueryDocument.Parse("this is not C#");

        var compiled = await CreateCompiler().CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.False(compiled.IsSuccess);
        Assert.Contains(compiled.Diagnostics, diagnostic => diagnostic.IsError);
    }

    [Fact]
    public async Task SingleTopLevelFunctionRunsWithoutExplicitCall()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Statements" />

            void Hello() => System.Console.WriteLine("Hello");
            """);

        var text = await CompileAndRunAsync(document);

        Assert.Contains("Hello", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SingleTopLevelAsyncFunctionIsAwaited()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Statements" />

            async System.Threading.Tasks.Task Greet()
            {
                await System.Threading.Tasks.Task.Yield();
                System.Console.WriteLine("after-await");
            }
            """);

        var text = await CompileAndRunAsync(document);

        Assert.Contains("after-await", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TopLevelMainFunctionIsPreferred()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Statements" />

            void Main() => System.Console.WriteLine("main");
            void Other() => System.Console.WriteLine("other");
            """);

        var text = await CompileAndRunAsync(document);

        Assert.Contains("main", text, StringComparison.Ordinal);
        Assert.DoesNotContain("other", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExplicitEntryPointRunsRequestedFunction()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Statements" />

            void Main() => System.Console.WriteLine("main");
            void Main2() => System.Console.WriteLine("main-2");
            """);

        var compiled = await CreateCompiler().CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath(), EntryPoint = "Main2" },
            CancellationToken.None);
        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", compiled.Query!, sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        var text = string.Concat(sink.Chunks.Select(chunk => chunk.Text));
        Assert.Contains("main-2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("main\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingExplicitEntryPointFailsLoudly()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Statements" />

            void Main2() => System.Console.WriteLine("main-2");
            """);

        var compiled = await CreateCompiler().CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath(), EntryPoint = "Main3" },
            CancellationToken.None);
        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", compiled.Query!, sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Failed, summary.Status);
    }

    [Fact]
    public async Task LoneThrowStatementCompilesAsStatement()
    {
        // Roslyn 把整段 `throw new …;` 解析成无诊断的 ThrowExpressionSyntax；若被误判成表达式
        // 会包成 `return throw …` 报 CS8115（审计 P2-1）。它必须按语句编译并在运行时抛出。
        var document = QueryDocument.Parse("""
            <Query Kind="Statements" />

            throw new System.InvalidOperationException("boom");
            """);
        var compiled = await CreateCompiler().CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);
        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", compiled.Query!, sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Failed, summary.Status);
        var text = string.Concat(sink.Chunks.Select(chunk => chunk.Text));
        Assert.Contains("boom", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InspectionRendersIlAndPseudoCSharp()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Program" />

            class Point
            {
                public int X { get; set; }
                public int Y { get; set; }
            }

            void Main()
            {
                var point = new Point { X = 1, Y = 2 };
                System.Console.WriteLine(point.X + point.Y);
            }
            """);
        var compiled = await CreateCompiler().CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.NotNull(compiled.Query);

        var inspection = QueryInspector.Inspect(compiled.Query.AssemblyPath);

        Assert.False(inspection.IsEmpty);
        var point = inspection.Types.Single(type => type.Name == "Point");
        Assert.Contains(point.Methods, method => method.DisplayName == "Point.get_X ()");
        Assert.Contains(point.Methods, method => method.DisplayName == "Point.set_X (Int32)");

        var main = inspection.AllMethods.First(method => method.Name == "Main");
        Assert.NotEmpty(main.Il);
        Assert.NotEmpty(main.CSharp);
        Assert.All(main.Il, line => Assert.StartsWith("IL_", line.Text, StringComparison.Ordinal));
        Assert.Contains(main.CSharp, line => line.IlOffset is not null);
    }

    [Fact]
    public async Task InspectionFormatsTopLevelMainLikeDemo()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Program" />

            System.Console.WriteLine(1000);
            """);
        var compiled = await CreateCompiler().CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath(), Optimize = true },
            CancellationToken.None);

        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.NotNull(compiled.Query);

        var inspection = QueryInspector.Inspect(compiled.Query.AssemblyPath);

        var main = inspection.AllMethods.Single(method => method.DisplayName == "Main ()");
        Assert.Contains(main.CSharp, line => line.Text.Contains("Console.WriteLine", StringComparison.Ordinal));
        Assert.DoesNotContain(inspection.AllMethods, method =>
            method.DisplayName.Contains("<Main>", StringComparison.Ordinal));

        var root = inspection.Types[0];
        Assert.DoesNotContain(root.Methods, method => method.Name == ".ctor");

        Assert.All(main.Il, line => Assert.Matches(@"^IL_[0-9A-F]{4}\t", line.Text));
        Assert.Contains(main.Il, line => line.Text.Contains("// 1000", StringComparison.Ordinal));
    }

    [Fact]
    public void InspectionMissingAssemblyReturnsNote()
    {
        var inspection = QueryInspector.Inspect(Path.Combine(Path.GetTempPath(), "missing-query.dll"));

        Assert.True(inspection.IsEmpty);
        Assert.NotEmpty(inspection.Notes);
    }

    [Fact]
    public async Task RuntimeVersionSelectsReferencePack()
    {
        // 仅在本机装有 .NET 8 引用包时验证：选 8.0 编译时用 8 的引用程序集，
        // 因此看不到 .NET 9 才引入的 System.Threading.Lock。
        if (!HasReferencePack("8.0"))
        {
            return;
        }

        var document = QueryDocument.Parse("<Query Kind=\"Expression\" />\n\ntypeof(System.Threading.Lock)");
        var compiler = CreateCompiler();

        var defaultResult = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath(), Recompile = true },
            CancellationToken.None);
        Assert.True(defaultResult.IsSuccess, FormatDiagnostics(defaultResult));

        var net8Result = await compiler.CompileAsync(
            document,
            new CompileOptions
            {
                QueryDirectory = Path.GetTempPath(),
                Recompile = true,
                RuntimeVersion = "8.0",
            },
            CancellationToken.None);
        Assert.False(net8Result.IsSuccess);
        Assert.Contains(net8Result.Diagnostics, diagnostic => diagnostic.IsError);
    }

    private static bool HasReferencePack(string version)
    {
        var runtime = new DirectoryInfo(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (string.IsNullOrEmpty(root))
        {
            root = runtime.Parent?.Parent?.Parent?.FullName;
        }

        if (string.IsNullOrEmpty(root))
        {
            return false;
        }

        var packRoot = Path.Combine(root, "packs", "Microsoft.NETCore.App.Ref");
        return Directory.Exists(packRoot) && Directory.EnumerateDirectories(packRoot, version + ".*").Any();
    }

    [Fact]
    public async Task ConcurrentInProcessQueriesDoNotInterleaveConsoleOutput()
    {
        var alpha = await CompileForConcurrencyAsync("""
            <Query Kind="Statements" />

            System.Console.WriteLine("alpha-1");
            System.Threading.Thread.Sleep(50);
            System.Console.WriteLine("alpha-2");
            """);
        var beta = await CompileForConcurrencyAsync("""
            <Query Kind="Statements" />

            System.Console.WriteLine("beta-1");
            System.Threading.Thread.Sleep(50);
            System.Console.WriteLine("beta-2");
            """);

        var alphaSink = new CollectingSink();
        var betaSink = new CollectingSink();

        await Task.WhenAll(RunConcurrentAsync(alpha, alphaSink), RunConcurrentAsync(beta, betaSink));

        var alphaText = string.Concat(alphaSink.Chunks.Select(chunk => chunk.Text));
        var betaText = string.Concat(betaSink.Chunks.Select(chunk => chunk.Text));

        Assert.Equal(2, CountOccurrences(alphaText, "alpha-"));
        Assert.Equal(2, CountOccurrences(betaText, "beta-"));
        Assert.DoesNotContain("beta-", alphaText, StringComparison.Ordinal);
        Assert.DoesNotContain("alpha-", betaText, StringComparison.Ordinal);
    }

    private static async Task<CompiledQuery> CompileForConcurrencyAsync(string code)
    {
        var compiled = await CreateCompiler().CompileAsync(
            QueryDocument.Parse(code),
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);
        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        return compiled.Query ?? throw new InvalidOperationException("编译成功但没有产物。");
    }

    private static async Task RunConcurrentAsync(CompiledQuery query, CollectingSink sink)
    {
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("concurrent", query, sink, CancellationToken.None);
        Assert.Equal(QueryStatus.Completed, summary.Status);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static async Task<string> CompileAndRunAsync(QueryDocument document)
    {
        var compiled = await CreateCompiler().CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);
        Assert.True(compiled.IsSuccess, FormatDiagnostics(compiled));
        Assert.NotNull(compiled.Query);

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", compiled.Query, sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        return string.Concat(sink.Chunks.Select(chunk => chunk.Text));
    }

    private static RoslynQueryCompiler CreateCompiler() =>
        new(cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));

    private static string FormatDiagnostics(CompileResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message));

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
