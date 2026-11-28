using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Inspection;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class InspectionCacheTests
{
    [Fact]
    public async Task RepeatedInspectReturnsCachedInstance()
    {
        var assemblyPath = await CompileAsync("1 + 1");
        var service = new QueryInspectionService();

        var first = service.Inspect(assemblyPath);
        var second = service.Inspect(assemblyPath);

        Assert.Same(first, second);
    }

    [Fact]
    public async Task RewrittenAssemblyInvalidatesCache()
    {
        var assemblyPath = await CompileAsync("1 + 1");
        var target = Path.Combine(Path.GetTempPath(), "lp-inspect-" + Guid.NewGuid().ToString("N") + ".dll");
        try
        {
            File.Copy(assemblyPath, target, overwrite: true);
            var service = new QueryInspectionService();

            var first = service.Inspect(target);
            File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddHours(1));
            var second = service.Inspect(target);

            Assert.NotSame(first, second);
        }
        finally
        {
            File.Delete(target);
        }
    }

    [Fact]
    public async Task EntryExpiresAfterLifetime()
    {
        var assemblyPath = await CompileAsync("1 + 1");
        var time = new ManualTimeProvider();
        var service = new QueryInspectionService(timeProvider: time);

        var first = service.Inspect(assemblyPath);
        time.Now = time.Now.AddMinutes(6);
        var second = service.Inspect(assemblyPath);

        Assert.NotSame(first, second);
    }

    [Fact]
    public void MissingAssemblyReturnsEmptyResultWithoutCaching()
    {
        var service = new QueryInspectionService();
        var missing = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".dll");

        var first = service.Inspect(missing);
        var second = service.Inspect(missing);

        Assert.True(first.IsEmpty);
        Assert.NotEmpty(first.Notes);
        Assert.NotSame(first, second);
    }

    private static async Task<string> CompileAsync(string code)
    {
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));
        var compiled = await compiler.CompileAsync(
            QueryDocument.Parse(code),
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.True(compiled.IsSuccess, string.Join(Environment.NewLine, compiled.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(compiled.Query);
        return compiled.Query.AssemblyPath;
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
