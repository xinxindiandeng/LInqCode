using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Semantic;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 转到定义：当前文档里的符号给可跳转区间，引用的程序集给声明骨架。
/// </summary>
/// <remarks>
/// 【两类断言的意义不同】源码跳转要断言"区间文本正好是那个名字"——只断言 Kind 的话，
/// 偏移错几十个字符也能通过，而那正是用户唯一能感知的东西。
/// 元数据只能断言声明文本里的关键片段（成员太多，全文比对既脆又没意义）。
/// </remarks>
public sealed class DefinitionTests
{
    private static readonly CompileOptions Options = new() { QueryDirectory = Path.GetTempPath() };

    private static async Task<(DefinitionResult Result, string Code)> GoAsync(string codeWithCaret)
    {
        var caret = codeWithCaret.IndexOf('|');
        Assert.True(caret >= 0, "测试用例必须用 | 标出插入符");
        var code = codeWithCaret.Remove(caret, 1);
        var snapshot = DocumentSnapshot.FromCode(code, Options);
        var result = await new RoslynSemanticService().GetDefinitionAsync(snapshot, caret, CancellationToken.None);
        return (result, code);
    }

    [Fact]
    public async Task LocalFunctionJumpsBackToItsDeclaration()
    {
        var (result, code) = await GoAsync("""
            int Add(int a, int b) => a + b;
            Ad|d(1, 2);
            """);

        Assert.Equal(DefinitionKind.Source, result.Kind);
        Assert.Equal("Add", Segment(code, result.Range));
        Assert.Equal("Add", result.Title);
    }

    [Fact]
    public async Task TypeDeclarationInSameFileJumpsToItsName()
    {
        var (result, code) = await GoAsync("""
            class Widget { public int Size; }
            var w = new Wid|get();
            """);

        Assert.Equal(DefinitionKind.Source, result.Kind);
        Assert.Equal("Widget", Segment(code, result.Range));
    }

    [Fact]
    public async Task LocalVariableJumpsToItsDeclarator()
    {
        var (result, code) = await GoAsync("""
            var total = 3;
            tot|al = total + 1;
            """);

        // 光标在第二行的 total 上：位置必须落在第一行那个声明上，而不是当前这个引用。
        Assert.Equal(DefinitionKind.Source, result.Kind);
        Assert.Equal("total", Segment(code, result.Range));
        Assert.True(result.Range.Start < code.IndexOf("total = total", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FrameworkTypeShowsDeclarationSkeleton()
    {
        var (result, _) = await GoAsync("""
            str|ing text = "a";
            """);

        Assert.Equal(DefinitionKind.Metadata, result.Kind);
        Assert.Equal("System.String", result.Title);
        Assert.Contains("namespace System", result.Declaration, StringComparison.Ordinal);
        Assert.Contains("class String", result.Declaration, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(result.AssemblyName), "元数据符号应该带上程序集名");
    }

    [Fact]
    public async Task FrameworkMethodShowsItsOverloadOnly()
    {
        var (result, _) = await GoAsync("""
            var upper = "a".Tri|m();
            """);

        Assert.Equal(DefinitionKind.Metadata, result.Kind);
        Assert.Equal("System.String.Trim", result.Title);
        Assert.Contains("public string Trim()", result.Declaration, StringComparison.Ordinal);

        // 只显示当前符号：方法的定义视图里不该再铺开 String 的 200 个成员。
        Assert.DoesNotContain("Length { get; }", result.Declaration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExtensionMethodJumpsToTheOriginalStaticMethod()
    {
        var (result, _) = await GoAsync("""
            var numbers = new List<int>();
            numbers.Wh|ere(n => n > 0);
            """);

        // 调用点看到的是少一个 this 参数的 reduced 版本，定义要给原始静态方法。
        Assert.Equal(DefinitionKind.Metadata, result.Kind);
        Assert.Contains("Enumerable.Where", result.Title, StringComparison.Ordinal);
        Assert.Contains("Where<TSource>", result.Declaration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnumMembersAreListed()
    {
        var (result, _) = await GoAsync("""
            var color = ConsoleCo|lor.Red;
            """);

        Assert.Equal(DefinitionKind.Metadata, result.Kind);
        Assert.Equal("System.ConsoleColor", result.Title);
        Assert.Contains("enum ConsoleColor", result.Declaration, StringComparison.Ordinal);
        Assert.Contains("Red = 12", result.Declaration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SkeletonOmitsCompilerGeneratedAccessors()
    {
        var (result, _) = await GoAsync("""
            var list = new Li|st<int>();
            """);

        Assert.Equal(DefinitionKind.Metadata, result.Kind);
        Assert.Contains("class List<T>", result.Declaration, StringComparison.Ordinal);
        Assert.Contains("public int Count { get; }", result.Declaration, StringComparison.Ordinal);
        Assert.DoesNotContain("get_Count", result.Declaration, StringComparison.Ordinal);
        Assert.DoesNotContain("<>", result.Declaration, StringComparison.Ordinal);

        // 构造泛型必须退回开放定义：写成 IList<int> 会让人以为 List<T> 只服务 int。
        Assert.Contains("IList<T>", result.Declaration, StringComparison.Ordinal);
        Assert.DoesNotContain("IList<int>", result.Declaration, StringComparison.Ordinal);

        // 命名空间合成点分形式，不是逐级嵌套的大括号。
        Assert.Contains("namespace System.Collections.Generic", result.Declaration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhitespaceHasNoDefinition()
    {
        var (result, _) = await GoAsync("""
            var n = 1;
            |
            """);

        Assert.Equal(DefinitionKind.None, result.Kind);
    }

    [Fact]
    public async Task NamespaceHasNoDefinition()
    {
        var (result, _) = await GoAsync("""
            Sys|tem.Console.WriteLine(1);
            """);

        Assert.Equal(DefinitionKind.None, result.Kind);
    }

    /// <summary>取区间上的原文，用于断言"跳到了哪个词上"。</summary>
    private static string Segment(string code, SourceRange range) =>
        range.IsEmpty || range.End > code.Length
            ? string.Empty
            : code.Substring(range.Start, range.Length);
}
