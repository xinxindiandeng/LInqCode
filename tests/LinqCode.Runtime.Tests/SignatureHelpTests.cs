using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Semantic;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 方法调用参数提示：光标落在实参列表里时，给出"当前这一位是什么形参、什么类型"。
/// </summary>
/// <remarks>
/// 【为什么用"数逗号"作为核心断言】用户敲的是 <c>Bar(1, |</c>，第三个实参根本还不存在；
/// 断言"当前形参下标"比断言某个 Argument 节点更贴近真实输入状态。
/// </remarks>
public sealed class SignatureHelpTests
{
    private static readonly CompileOptions Options = new() { QueryDirectory = Path.GetTempPath() };

    private static async Task<SignatureHelp> AnalyzeAsync(string codeWithCaret)
    {
        var caret = codeWithCaret.IndexOf('|');
        Assert.True(caret >= 0, "测试用例必须用 | 标出插入符");
        var snapshot = DocumentSnapshot.FromCode(codeWithCaret.Remove(caret, 1), Options);
        return await new RoslynSemanticService().GetSignatureHelpAsync(snapshot, caret, CancellationToken.None);
    }

    private static SignatureHint Primary(SignatureHelp help)
    {
        Assert.False(help.IsEmpty, "应该至少有一条签名");
        return help.Signatures[help.ActiveSignature];
    }

    [Fact]
    public async Task ShowsSignatureWhenCaretInsideArgumentList()
    {
        var signature = Primary(await AnalyzeAsync("""
            void Foo(int count, string name) { }
            Foo(|
            """));

        Assert.Equal(2, signature.Parameters.Count);
        Assert.Equal(0, signature.ActiveParameter);
        Assert.Equal("int", signature.Parameters[0].TypeName);
        Assert.Equal("count", signature.Parameters[0].Name);
        Assert.Equal("string", signature.Parameters[1].TypeName);
        Assert.Contains("Foo(", signature.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActiveParameterFollowsCommas()
    {
        var help = await AnalyzeAsync("""
            void Bar(int a, string b, bool c) { }
            Bar(1, |
            """);

        Assert.Equal(1, Primary(help).ActiveParameter);

        var third = await AnalyzeAsync("""
            void Bar(int a, string b, bool c) { }
            Bar(1, "x", |
            """);
        Assert.Equal(2, Primary(third).ActiveParameter);
    }

    [Fact]
    public async Task CursorBeforeFirstCommaStaysOnFirstParameter()
    {
        var help = await AnalyzeAsync("""
            void Bar(int a, string b) { }
            Bar(12|
            """);

        Assert.Equal(0, Primary(help).ActiveParameter);
    }

    [Fact]
    public async Task NoHintAfterClosingParenthesis()
    {
        var help = await AnalyzeAsync("""
            void Bar(int a) { }
            Bar(1)|
            """);

        Assert.True(help.IsEmpty);
    }

    [Fact]
    public async Task NoHintOutsideInvocation()
    {
        var help = await AnalyzeAsync("var value = 1;|");

        Assert.True(help.IsEmpty);
    }

    [Fact]
    public async Task ListsOverloadsForFrameworkMethods()
    {
        var help = await AnalyzeAsync("string.Concat(|");

        // string.Concat 有十来个重载，这里只要求"有多条"且每条都叫 Concat。
        Assert.True(help.Signatures.Count > 1, "重载方法应列出多条签名");
        // 泛型重载写成 Concat<T>(…)，所以只断言名字部分。
        Assert.All(help.Signatures, signature => Assert.Contains("Concat", signature.Signature, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NestedInvocationUsesInnermostArguments()
    {
        var help = await AnalyzeAsync("Math.Max(Math.Abs(|");

        Assert.Contains("Abs(", Primary(help).Signature, StringComparison.Ordinal);
        Assert.Equal(0, Primary(help).ActiveParameter);
    }

    [Fact]
    public async Task ParamsParameterStaysActiveForExtraArguments()
    {
        var help = await AnalyzeAsync("""
            var text = string.Join(",", "a", |
            """);

        // string.Join 有多条 params 重载（char/string、数组/ReadOnlySpan），全部都要停在最后一个形参上。
        var withParams = help.Signatures
            .Where(item => item.Parameters.Count > 0 && item.Parameters[^1].IsParams)
            .ToList();
        Assert.NotEmpty(withParams);
        Assert.All(withParams, signature => Assert.Equal(signature.Parameters.Count - 1, signature.ActiveParameter));
    }

    [Fact]
    public async Task NamedArgumentSelectsParameterByName()
    {
        var help = await AnalyzeAsync("""
            void Named(int alpha, string beta, bool gamma) { }
            Named(beta: |
            """);

        var signature = Primary(help);
        Assert.Equal(1, signature.ActiveParameter);
        Assert.Equal("beta", signature.Parameters[1].Name);
    }

    [Fact]
    public async Task ConstructorSignatureStartsWithNew()
    {
        var help = await AnalyzeAsync("var list = new List<int>(|");

        Assert.Contains("new List<int>(", Primary(help).Signature, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IndexerUsesBracketSignature()
    {
        var help = await AnalyzeAsync("""
            var map = new Dictionary<string, int>();
            map[|
            """);

        var signature = Primary(help);
        Assert.StartsWith("this[", signature.Signature, StringComparison.Ordinal);
        Assert.Equal("key", signature.Parameters[0].Name);
    }

    [Fact]
    public async Task ExtensionMethodHidesReceiverParameter()
    {
        var help = await AnalyzeAsync("""
            var numbers = new List<int> { 1 };
            numbers.Where(|
            """);

        var signature = Primary(help);
        Assert.DoesNotContain("this ", signature.Signature, StringComparison.Ordinal);
        Assert.Single(signature.Parameters);
        Assert.Equal("predicate", signature.Parameters[0].Name);
    }

    [Fact]
    public async Task OptionalParameterShowsDefaultValue()
    {
        var signature = Primary(await AnalyzeAsync("""
            void WithDefault(int size = 16, bool flag = false) { }
            WithDefault(|
            """));

        Assert.True(signature.Parameters[0].IsOptional);
        Assert.Contains("= 16", signature.Parameters[0].Label, StringComparison.Ordinal);
        Assert.Contains("= false", signature.Parameters[1].Label, StringComparison.Ordinal);
    }

    /// <remarks>
    /// 查询体里只能写局部函数，而局部函数是语句、不是成员声明——C# 不允许给它挂 XML 文档注释，
    /// 所以"用户自己写的帮助文本"在当前宿主里注定是空的。这里锁定的行为是：没有文档时字段为空、
    /// 签名与形参照样完整，不因为取不到注释就退化成空提示。
    /// </remarks>
    [Fact]
    public async Task MissingDocumentationLeavesSignatureIntact()
    {
        var signature = Primary(await AnalyzeAsync("""
            /// <summary>求和</summary>
            /// <param name="left">左操作数</param>
            int Add(int left, int right) => left + right;
            Add(|
            """));

        Assert.Null(signature.Documentation);
        Assert.Null(signature.Parameters[0].Documentation);
        Assert.Equal(2, signature.Parameters.Count);
        Assert.StartsWith("Add(", signature.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefAndOutModifiersAppearInLabel()
    {
        var signature = Primary(await AnalyzeAsync("""
            void Modify(ref int value, out string text) { text = string.Empty; }
            Modify(|
            """));

        Assert.StartsWith("ref int value", signature.Parameters[0].Label, StringComparison.Ordinal);
        Assert.StartsWith("out string text", signature.Parameters[1].Label, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ParameterlessOverloadReportsNoActiveParameter()
    {
        var signature = Primary(await AnalyzeAsync("var text = new List<int>().Count.ToString(|"));

        Assert.Empty(signature.Parameters);
        Assert.Equal(-1, signature.ActiveParameter);
    }

    /// <summary>光标落在某个实参上时，编辑器要能圈出"就是这个"。区间必须是文档坐标且文本对得上。</summary>
    [Fact]
    public async Task ActiveArgumentCoversTheArgumentUnderCaret()
    {
        var (help, code) = await AnalyzeWithCodeAsync("""
            string.Join(", ", "a|", "b");
            """);

        Assert.False(help.ActiveArgument.IsEmpty, "光标在实参内部时应该有可高亮的区间");
        Assert.Equal("\"a\"", code.Substring(help.ActiveArgument.Start, help.ActiveArgument.Length));
    }

    /// <summary>刚敲完逗号、还没写实参时不圈任何东西——此时圈出的是空位，只会误导。</summary>
    [Fact]
    public async Task ActiveArgumentIsEmptyRightAfterComma()
    {
        var (help, _) = await AnalyzeWithCodeAsync("""
            string.Join(", ", "a", |
            """);

        Assert.True(help.ActiveArgument.IsEmpty);
    }

    /// <summary>方法名里不该被当成实参：光标在 <c>Join</c> 上时没有区间。</summary>
    [Fact]
    public async Task ActiveArgumentIsEmptyWhenCaretIsBeforeOpenParen()
    {
        var (help, _) = await AnalyzeWithCodeAsync("""
            var text = string.Jo|in(", ", "a");
            """);

        Assert.True(help.IsEmpty || help.ActiveArgument.IsEmpty);
    }

    /// <summary>↑/↓ 走位：两端绕回，不能卡住。</summary>
    [Fact]
    public void ActiveIndexWrapsInBothDirections()
    {
        var help = new SignatureHelp(
            new[]
            {
                Hint("A()"),
                Hint("B()"),
                Hint("C()"),
            });

        Assert.Equal(0, help.IndexAtOffset(0));
        Assert.Equal(1, help.IndexAtOffset(1));
        Assert.Equal(2, help.IndexAtOffset(2));
        Assert.Equal(0, help.IndexAtOffset(3));
        Assert.Equal(2, help.IndexAtOffset(-1));
        Assert.Equal(1, help.IndexAtOffset(-2));
        Assert.Equal(2, help.IndexAtOffset(-4));
    }

    private static SignatureHint Hint(string signature) =>
        new(signature, null, Array.Empty<ParameterHint>(), -1);

    private static async Task<(SignatureHelp Help, string Code)> AnalyzeWithCodeAsync(string codeWithCaret)
    {
        var caret = codeWithCaret.IndexOf('|');
        Assert.True(caret >= 0, "测试用例必须用 | 标出插入符");
        var code = codeWithCaret.Remove(caret, 1);
        var snapshot = DocumentSnapshot.FromCode(code, Options);
        var help = await new RoslynSemanticService().GetSignatureHelpAsync(snapshot, caret, CancellationToken.None);
        return (help, code);
    }
}
