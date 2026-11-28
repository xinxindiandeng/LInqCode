using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Semantic;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 类型推断补全：源码写到一半（绑定失败）时，仍能从上下文推出接收者类型并列出成员。
/// </summary>
/// <remarks>
/// 【为什么这些用例都是"残缺代码"】用户在 <c>list.Where(x =&gt; x.</c> 处按 Ctrl+Space 时，
/// 源码本来就缺右括号，Roslyn 整体绑定失败。如果只认 <c>GetTypeInfo</c>，这一处补全就是空表。
/// 用例刻意保持残缺形态，锁定"残缺也要有成员"这一条行为。
/// <para>
/// 其中基础 lambda / 投影 / 查询语法等场景 Roslyn 的错误容忍绑定已经能救回来（实测 15 个残缺场景只有 1 个空表），
/// 这些用例的价值是回归锁定；<see cref="AnonymousProjectionMembersAreInferred"/> 与
/// <see cref="MemberChainOverAnonymousProjectionResolves"/> 才走自建的合成路径。
/// </para>
/// </remarks>
public sealed class TypeInferenceCompletionTests
{
    private static readonly CompileOptions Options = new() { QueryDirectory = Path.GetTempPath() };

    private static (DocumentSnapshot Snapshot, int Caret) At(string codeWithCaret)
    {
        var caret = codeWithCaret.IndexOf('|');
        Assert.True(caret >= 0, "测试用例必须用 | 标出插入符");
        return (DocumentSnapshot.FromCode(codeWithCaret.Remove(caret, 1), Options), caret);
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string codeWithCaret)
    {
        var (snapshot, caret) = At(codeWithCaret);
        return await new RoslynSemanticService().GetCompletionsAsync(snapshot, caret, CancellationToken.None);
    }

    [Fact]
    public async Task LinqLambdaParameterIsInferredFromOperator()
    {
        const string code = "var list = new List<int> { 1, 2 };\nlist.Where(x => x.ToS|";
        var items = await CompleteAsync(code + ")");

        var toString = Assert.Single(items, item => item.DisplayText == "ToString");
        Assert.Equal("Method", toString.Kind);
        Assert.Equal("var list = new List<int> { 1, 2 };\nlist.Where(x => x.".Length, toString.ReplacementStart);
        Assert.Equal(3, toString.ReplacementLength);
        Assert.Contains("int.ToString", toString.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinqLambdaParameterListsMembersWithEmptyPrefix()
    {
        // `x.` 之后什么都没打就按 Ctrl+Space：前缀为空，也要给出 int 的成员。
        var items = await CompleteAsync("var list = new List<int>();\nlist.Where(x => x.|)");

        Assert.NotEmpty(items);
        var compareTo = Assert.Single(items, item => item.DisplayText == "CompareTo");
        Assert.Equal("int", compareTo.TypeHint);
    }

    [Fact]
    public async Task MemberChainOverInferredReceiverResolves()
    {
        // `x.Length` 本身也绑不上（外层 lambda 失败会连带整棵表达式），必须靠合成链再走一层。
        var items = await CompleteAsync("var list = new List<string>();\nlist.Where(x => x.Length.ToS|)");

        Assert.Contains(items, item => item.DisplayText == "ToString");
        Assert.DoesNotContain(items, item => item.DisplayText == "Length");
    }

    [Fact]
    public async Task NestedLambdaInfersInnerParameterFromOuterInference()
    {
        var items = await CompleteAsync(
            "var nested = new List<List<int>>();\nnested.Where(x => x.Any(y => y.ToS|))");

        var toString = Assert.Single(items, item => item.DisplayText == "ToString");
        Assert.Contains("int.ToString", toString.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NestedLambdaListsAllMembersOfInferredType()
    {
        var items = await CompleteAsync(
            "var nested = new List<List<int>>();\nnested.Where(x => x.Any(y => y.|))");

        Assert.Contains(items, item => item.DisplayText == "CompareTo" && item.TypeHint == "int");
    }

    [Fact]
    public async Task QueryableLambdaUnwrapsExpressionDelegate()
    {
        var items = await CompleteAsync(
            "var query = new List<int>().AsQueryable().Where(x => x.ToS|)");

        Assert.Contains(items, item => item.DisplayText == "ToString");
    }

    [Fact]
    public async Task DelegateAssignmentInfersLambdaParameter()
    {
        var items = await CompleteAsync("Func<string, int> f = s => s.Len|");

        var length = Assert.Single(items, item => item.DisplayText == "Length");
        Assert.Equal("int", length.TypeHint);
    }

    [Fact]
    public async Task ExplicitlyTypedLambdaParameterStillWorks()
    {
        var items = await CompleteAsync("Action<Uri> action = (Uri x) => x.Host.|");

        Assert.Contains(items, item => item.DisplayText == "Length");
    }

    [Fact]
    public async Task StaticGenericMethodArgumentInfersParameter()
    {
        var items = await CompleteAsync("Array.ForEach(new[] { new Uri(\"http://a\") }, u => u.Host.|)");

        Assert.Contains(items, item => item.DisplayText == "Length");
    }

    [Fact]
    public async Task QuerySyntaxRangeVariableFallsBackToSourceSequence()
    {
        var items = await CompleteAsync(
            "var q = from item in new List<DateTime>() where item.Da| select item;");

        Assert.Contains(items, item => item.DisplayText == "Date");
        Assert.DoesNotContain(items, item => item.DisplayText == "Where");
    }

    [Fact]
    public async Task QuerySyntaxJoinVariableIsInferred()
    {
        var items = await CompleteAsync(
            "var q = from a in new List<string>() join b in new List<Uri>() on a.Length equals b.Port where b.| select a;");

        Assert.Contains(items, item => item.DisplayText == "Host");
    }

    [Fact]
    public async Task AnonymousProjectionMembersAreInferred()
    {
        // 匿名类型只在绑定成功时才存在，补全时整条链失败 → Roslyn 给不出 a 的类型，
        // 必须回到 `Select(x => new { ... })` 的初始化器里把成员名与类型读出来。
        var items = await CompleteAsync(
            "var list = new List<string>();\nlist.Select(x => new { x.Length, Name = x.Trim() }).Where(a => a.Le|)");

        var length = Assert.Single(items, item => item.DisplayText == "Length");
        Assert.Equal("Property", length.Kind);
        Assert.Equal("int", length.TypeHint);
        Assert.Equal("Length", length.InsertText);
    }

    [Fact]
    public async Task AnonymousProjectionListsAllMembersWithoutPrefix()
    {
        var items = await CompleteAsync(
            "var list = new List<string>();\nlist.Select(x => new { x.Length, Name = x.Trim() }).Where(a => a.|)");

        // 匿名类型同样继承 object 的成员（Equals/GetHashCode/ToString…），所以这里只断言投影出来的两个。
        Assert.Contains(items, item => item.DisplayText == "Length" && item.TypeHint == "int");
        Assert.Contains(items, item => item.DisplayText == "Name" && item.TypeHint == "string");
    }

    [Fact]
    public async Task MemberChainOverAnonymousProjectionResolves()
    {
        var items = await CompleteAsync(
            "var list = new List<string>();\nlist.Select(x => new { x.Length }).Where(a => a.Length.ToS|)");

        Assert.Contains(items, item => item.DisplayText == "ToString");
    }

    [Fact]
    public async Task UnresolvableReceiverStaysEmpty()
    {
        // 推断不出来时宁可空表，也不退回"全量符号"误导用户。
        var items = await CompleteAsync("var list = new List<int>();\nlist.Where(x => missing.|)");

        Assert.Empty(items);
    }
}
