using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Inspection;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>IL 视图中每种查询模式的起始方法都必须显示为 Main。</summary>
public sealed class InspectionEntryNamingTests
{
    [Fact]
    public async Task ExpressionQueryEntryIsNamedMain()
    {
        var inspection = await InspectAsync("1 + 1");

        Assert.Equal("Main ()", inspection.AllMethods.First().DisplayName);
    }

    [Fact]
    public async Task TopLevelStatementsProgramEntryIsNamedMain()
    {
        var inspection = await InspectAsync("<Query Kind=\"Program\" />\n\nSystem.Console.WriteLine(\"hi\");");

        Assert.Equal("Program", inspection.Types[0].FullName);
        Assert.Equal("Main ()", inspection.AllMethods.First().DisplayName);
    }

    private static async Task<QueryInspection> InspectAsync(string code)
    {
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));
        var compiled = await compiler.CompileAsync(
            QueryDocument.Parse(code),
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.True(compiled.IsSuccess, string.Join(Environment.NewLine, compiled.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(compiled.Query);
        return QueryInspector.Inspect(compiled.Query.AssemblyPath);
    }
}
