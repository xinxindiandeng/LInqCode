using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class ExternalReferenceTests
{
    [Fact]
    public async Task InProcessQueryLoadsReferencedAssemblyAtRuntime()
    {
        var directory = CreateTempDirectory();
        try
        {
            var reference = CompileProbeLibrary(directory);
            var query = await CompileAsync(directory, reference);

            var sink = new CollectingSink();
            await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
            await session.StartAsync(CancellationToken.None);
            var summary = await session.ExecuteAsync("external", query, sink, CancellationToken.None);

            Assert.Equal(QueryStatus.Completed, summary.Status);
            Assert.Contains(sink.Chunks, chunk => chunk.Text?.Contains("external-ok", StringComparison.Ordinal) == true);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Fact]
    public async Task ProcessQueryLoadsReferencedAssemblyAtRuntime()
    {
        var hostPath = FindHostPath();
        if (hostPath is null)
        {
            return;
        }

        var cache = CreateTempDirectory();
        try
        {
            var reference = CompileProbeLibrary(cache);
            var compiler = new RoslynQueryCompiler(cacheRoot: cache);
            var query = await CompileAsync(compiler, cache, reference);

            var options = new ExecutionOptions
            {
                UseProcessIsolation = true,
                HostPath = hostPath,
                SoftCancelMs = 2_000,
                HardCancelMs = 5_000,
                WorkingDirectory = Path.GetTempPath(),
                CompileCacheRoot = cache,
            };
            await using var session = new ProcessQuerySession(options);
            await session.StartAsync(CancellationToken.None);

            var sink = new CollectingSink();
            var summary = await session.ExecuteAsync("external-host", query, sink, CancellationToken.None);

            Assert.Equal(QueryStatus.Completed, summary.Status);
            // 图形界面的进程会话不再生成纯文本，表达式结果只看 Html。
            Assert.Contains(sink.Chunks, chunk => (chunk.Text ?? chunk.Html)?.Contains("external-ok", StringComparison.Ordinal) == true);
        }
        finally
        {
            DeleteDirectory(cache);
        }
    }

    /// <summary>
    /// 文件头里的 <c>&lt;Reference&gt;</c> 是相对查询目录写的相对路径 —— 这条链路
    /// （头部 → Compose → 编译器）以前是断的：Arc 只喂 NuGet 结果，头部声明被静默忽略。
    /// </summary>
    [Fact]
    public async Task RelativeHeaderReferenceIsCompiled()
    {
        var directory = CreateTempDirectory();
        try
        {
            CompileProbeLibrary(directory);
            var header = new QueryHeader();
            header.References.Add("ExternalProbe.dll");

            var result = await new RoslynQueryCompiler(cacheRoot: Path.Combine(directory, "cache")).CompileAsync(
                QueryDocument.Parse("ExternalProbe.Value.Get()"),
                new CompileOptions
                {
                    QueryDirectory = directory,
                    AdditionalReferences = HeaderReferences.Compose(header),
                    Recompile = true,
                },
                CancellationToken.None);

            Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
            Assert.Empty(result.MissingReferences);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    /// <summary>引用的文件不存在时要进 <c>MissingReferences</c>，由界面报「缺少引用」而不是让用户对着 CS0246 猜。</summary>
    [Fact]
    public async Task MissingHeaderReferenceIsReportedByName()
    {
        var directory = CreateTempDirectory();
        try
        {
            var header = new QueryHeader();
            header.References.Add("libs/nope.dll");

            var result = await new RoslynQueryCompiler(cacheRoot: Path.Combine(directory, "cache")).CompileAsync(
                QueryDocument.Parse("1 + 1"),
                new CompileOptions
                {
                    QueryDirectory = directory,
                    AdditionalReferences = HeaderReferences.Compose(header),
                    Recompile = true,
                },
                CancellationToken.None);

            Assert.Contains("libs/nope.dll", result.MissingReferences);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    private static async Task<CompiledQuery> CompileAsync(string directory, string reference) =>
        await CompileAsync(new RoslynQueryCompiler(cacheRoot: Path.Combine(directory, "cache")), directory, reference);

    private static async Task<CompiledQuery> CompileAsync(
        RoslynQueryCompiler compiler,
        string directory,
        string reference)
    {
        var result = await compiler.CompileAsync(
            QueryDocument.Parse("ExternalProbe.Value.Get()"),
            new CompileOptions
            {
                QueryDirectory = directory,
                AdditionalReferences = [reference],
                Recompile = true,
            },
            CancellationToken.None);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        return result.Query!;
    }

    private static string CompileProbeLibrary(string directory)
    {
        var source = """
            namespace ExternalProbe;

            public static class Value
            {
                public static string Get() => "external-ok";
            }
            """;
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        var references = tpa
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "ExternalProbe",
            [syntaxTree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var path = Path.Combine(directory, "ExternalProbe.dll");
        var result = compilation.Emit(path);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.ToString())));
        return path;
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "lp-external", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 找 <c>LinqCode.Host</c> 的构建产物；配置名按实际输出目录取，不写死 <c>debug</c>
    /// （CI 用 <c>-c Release</c>，写死会让调用方静默跳过），Unix 上也没有 <c>.exe</c> 后缀。
    /// </summary>
    private static string? FindHostPath()
    {
        var helper = OperatingSystem.IsWindows() ? "LinqCode.Host.exe" : "LinqCode.Host";
        var candidate = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "LinqCode.Host",
            ConfigurationName,
            helper));
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>配置目录名（debug / release），从自身输出目录向上取。</summary>
    private static string ConfigurationName
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
                 directory is not null;
                 directory = directory.Parent)
            {
                if (string.Equals(directory.Name, "debug", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(directory.Name, "release", StringComparison.OrdinalIgnoreCase))
                {
                    return directory.Name;
                }
            }

            return "debug";
        }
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
