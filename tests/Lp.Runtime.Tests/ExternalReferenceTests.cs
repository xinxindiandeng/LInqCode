using Lp.Abstractions.Execution;
using Lp.Abstractions.Results;
using Lp.Core.Queries;
using Lp.Runtime.Compilation;
using Lp.Runtime.Execution;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Lp.Runtime.Tests;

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
            Assert.Contains(sink.Chunks, chunk => chunk.Text?.Contains("external-ok", StringComparison.Ordinal) == true);
        }
        finally
        {
            DeleteDirectory(cache);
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

    private static string? FindHostPath()
    {
        var candidate = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "Lp.Host",
            "debug",
            "Lp.Host.exe"));
        return File.Exists(candidate) ? candidate : null;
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
