using LinqCode.Abstractions.Semantic;
using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 语义编译选项合成：头部引用、还原路径、运行时覆盖必须是编译器同口径，
/// WPF 与 Arc 都靠这层，任何一项漏掉都会让编辑器「能跑但一路红线」。
/// </summary>
public sealed class SemanticCompileOptionsTests
{
    [Fact]
    public void UsesHeaderReferencesAndAppendsRestoredPaths()
    {
        var header = new QueryHeader { RuntimeVersion = "8.0" };
        header.References.Add("libs/a.dll");

        var options = SemanticCompileOptions.Create(header, @"C:\queries", ["nuget/x.dll"]);

        Assert.Equal(@"C:\queries", options.QueryDirectory);
        Assert.Equal("8.0", options.RuntimeVersion);
        Assert.Equal(["libs/a.dll", "nuget/x.dll"], options.AdditionalReferences);
    }

    [Fact]
    public void RuntimeOverrideWinsOverHeader()
    {
        var header = new QueryHeader { RuntimeVersion = "8.0" };

        Assert.Equal("10.0", SemanticCompileOptions.Create(header, null, runtimeOverride: "10.0").RuntimeVersion);
        Assert.Equal("8.0", SemanticCompileOptions.Create(header, null, runtimeOverride: null).RuntimeVersion);
    }

    [Fact]
    public void BlankDirectoryFallsBackToCurrentDirectory()
    {
        Assert.Equal(
            Environment.CurrentDirectory,
            SemanticCompileOptions.Create(new QueryHeader(), "  ").QueryDirectory);
    }

    [Fact]
    public void NullHeaderThrows()
    {
        Assert.Throws<ArgumentNullException>(() => SemanticCompileOptions.Create(null!, null));
    }
}
