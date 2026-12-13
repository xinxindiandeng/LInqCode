using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>内联 #r 的编译面：生成的源码不能残留 nuget 指令；非 nuget 形式给友好诊断。</summary>
public sealed class InlineNuGetDirectiveTests
{
    [Fact]
    public void GeneratedSourceDropsTheNuGetDirective()
    {
        var document = QueryDocument.Parse("""
            <Query Kind="Statements"></Query>

            #r "nuget:Dapper, 2.1.35"
            using Dapper;

            typeof(SqlMapper).Name.Dump();
            """);

        var generated = WrapperGenerator.Generate(document);

        // 修前：#r 行要么被当成 trivia 静默丢掉（还留下误导的 CS0246），要么原样进方法体报 CS7011。
        Assert.DoesNotContain("nuget:", generated.Source, StringComparison.Ordinal);
        Assert.Contains("using Dapper;", generated.Source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonNuGetInlineReferenceGetsAFriendlyDiagnostic()
    {
        var document = QueryDocument.Parse("#r \"Some.Local.dll\"\n1 + 1");
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));

        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        var diagnostic = Assert.Single(compiled.Diagnostics);
        Assert.Equal("RT.REFERENCE_UNSUPPORTED", diagnostic.Id);
        Assert.Equal(1, diagnostic.StartLine);
        Assert.Contains("nuget", diagnostic.Message, StringComparison.Ordinal);
    }
}
