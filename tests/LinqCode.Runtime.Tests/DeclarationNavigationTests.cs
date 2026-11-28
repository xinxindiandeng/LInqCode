using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Semantic;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 声明窗口里的逐层导航：成员行是"可点的"，点进去拿到的是那一条成员自己的声明视图。
/// </summary>
/// <remarks>
/// 【为什么这些断言必须落在服务端】UI 只拿到"文本 + 锚点 + 一个字符串键"，能验证的东西有限；
/// 真正会出错的地方是"键生成得对不对、按这个键还能不能解析回同一个符号"——
/// 这两个失败都不报错，只表现为"点了没反应"。所以测试直接从骨架里取锚点、走同一条回转链路。
/// <para>
/// 锚点的区间还必须与文本严格对齐：错一个字符，下划线就画到隔壁单词上，
/// 而这种偏移错位在截图里极容易被当成"渲染问题"而不是"生成问题"。
/// </para>
/// </remarks>
public sealed class DeclarationNavigationTests
{
    private static readonly CompileOptions Options = new() { QueryDirectory = Path.GetTempPath() };

    /// <summary>取"类型骨架 + 服务 + 快照"三件套：后两者用于模拟点击后的第二次查询。</summary>
    private static async Task<(RoslynSemanticService Service, DocumentSnapshot Snapshot, DefinitionResult Result)>
        DescribeTypeAsync(string codeWithCaret)
    {
        var caret = codeWithCaret.IndexOf('|');
        Assert.True(caret >= 0, "测试用例必须用 | 标出插入符");
        var code = codeWithCaret.Remove(caret, 1);
        var snapshot = DocumentSnapshot.FromCode(code, Options);
        var service = new RoslynSemanticService();
        var result = await service.GetDefinitionAsync(snapshot, caret, CancellationToken.None);
        return (service, snapshot, result);
    }

    [Fact]
    public async Task TypeSkeletonExposesMemberAnchors()
    {
        var (_, _, result) = await DescribeTypeAsync("""
            str|ing text = "a";
            """);

        Assert.Equal(DefinitionKind.Metadata, result.Kind);
        Assert.True(result.HasAnchors, "类型的声明骨架里应该有可点击的成员行");

        // 每个锚点的区间都要落在文本内、非空、且互不重叠——重叠会让命中测试"命中错的那一行"。
        var previousEnd = 0;
        foreach (var anchor in result.Anchors)
        {
            Assert.False(string.IsNullOrWhiteSpace(anchor.Key));
            Assert.True(anchor.Length > 0);
            Assert.True(anchor.Start >= previousEnd, "锚点必须按文本顺序排列且不重叠");
            Assert.True(anchor.End <= result.Declaration.Length);

            var line = result.Declaration.Substring(anchor.Start, anchor.Length);
            Assert.False(string.IsNullOrWhiteSpace(line));
            Assert.Equal(line.TrimStart(), line);

            previousEnd = anchor.End;
        }

        // 命中测试：区间内的任意偏移都指向同一个锚点，区间外为 null（0 是 namespace 行）。
        var sample = result.Anchors[^1];
        Assert.Same(sample, result.AnchorAt(sample.Start));
        Assert.Same(sample, result.AnchorAt(sample.End - 1));
        Assert.Null(result.AnchorAt(sample.End));
        Assert.Null(result.AnchorAt(0));
        Assert.Null(result.AnchorAt(-1));
    }

    [Fact]
    public async Task ClickingAnOverloadShowsOnlyThatOverload()
    {
        var (service, snapshot, result) = await DescribeTypeAsync("""
            str|ing text = "a";
            """);

        var trim = result.Anchors.First(anchor =>
            anchor.Title.EndsWith(".Trim", StringComparison.Ordinal) &&
            anchor.Hint.Contains("char[]", StringComparison.Ordinal));

        var next = await service.DescribeDeclarationAsync(snapshot, trim.Key, CancellationToken.None);

        Assert.Equal(DefinitionKind.Metadata, next.Kind);
        Assert.Equal("System.String.Trim", next.Title);
        Assert.Contains("Trim(", next.Declaration, StringComparison.Ordinal);
        Assert.DoesNotContain("EndsWith", next.Declaration, StringComparison.Ordinal);

        // 成员视图里只剩"回到整个类型"这一个锚点：类型头。
        var back = Assert.Single(next.Anchors);
        Assert.Equal("System.String", back.Title);
        Assert.Contains("class String", next.Declaration.Substring(back.Start, back.Length), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClickingTheTypeHeaderGoesBackToTheWholeMemberList()
    {
        var (service, snapshot, result) = await DescribeTypeAsync("""
            var upper = "a".Tri|m();
            """);

        var back = Assert.Single(result.Anchors);
        var type = await service.DescribeDeclarationAsync(snapshot, back.Key, CancellationToken.None);

        Assert.Equal(DefinitionKind.Metadata, type.Kind);
        Assert.Equal("System.String", type.Title);
        Assert.Contains("EndsWith", type.Declaration, StringComparison.Ordinal);
        Assert.True(type.HasAnchors, "回到类型视图后成员行又要能点");
        Assert.True(type.Anchors.Count > 1);
    }

    [Fact]
    public async Task NestedTypeIsClickableAndShowsItsOwnMembers()
    {
        var (service, snapshot, result) = await DescribeTypeAsync("""
            var folder = Envi|ronment.SpecialFolder.ApplicationData;
            """);

        var nested = Assert.Single(
            result.Anchors,
            anchor => string.Equals(anchor.Title, "System.Environment.SpecialFolder", StringComparison.Ordinal));

        Assert.Contains("enum SpecialFolder", result.Declaration.Substring(nested.Start, nested.Length), StringComparison.Ordinal);

        var next = await service.DescribeDeclarationAsync(snapshot, nested.Key, CancellationToken.None);

        Assert.Equal(DefinitionKind.Metadata, next.Kind);
        Assert.Equal("System.Environment.SpecialFolder", next.Title);
        Assert.Contains("enum SpecialFolder", next.Declaration, StringComparison.Ordinal);
        Assert.Contains("ApplicationData", next.Declaration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnumMemberRowsAreClickable()
    {
        var (service, snapshot, result) = await DescribeTypeAsync("""
            var color = ConsoleCo|lor.Red;
            """);

        var member = result.Anchors.First(anchor => anchor.Title.EndsWith(".Red", StringComparison.Ordinal));
        Assert.Contains("Red = 12", result.Declaration.Substring(member.Start, member.Length), StringComparison.Ordinal);

        var next = await service.DescribeDeclarationAsync(snapshot, member.Key, CancellationToken.None);

        // 字段没有"成员列表"，视图退化成一行声明加一句说明——重点是它能解析，不是它有多大。
        Assert.Equal(DefinitionKind.Metadata, next.Kind);
        Assert.Contains("Red", next.Declaration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SourceSymbolSkeletonHasNoSelfAnchor()
    {
        var (_, _, result) = await DescribeTypeAsync("""
            int Add(int a, int b) => a + b;
            int sum = A|dd(1, 2);
            """);

        // 有源码的符号走 Source 分支（编辑器直接跳），不生成骨架也就没有锚点。
        Assert.Equal(DefinitionKind.Source, result.Kind);
        Assert.False(result.HasAnchors);
        Assert.Empty(result.Anchors);
    }

    [Fact]
    public async Task UnresolvableDeclarationIdReturnsNone()
    {
        var (service, snapshot, _) = await DescribeTypeAsync("""
            str|ing text = "a";
            """);

        Assert.True((await service.DescribeDeclarationAsync(snapshot, string.Empty, CancellationToken.None)).IsEmpty);
        Assert.True((await service.DescribeDeclarationAsync(snapshot, "   ", CancellationToken.None)).IsEmpty);
        Assert.True((await service.DescribeDeclarationAsync(snapshot, "T:No.Such.Type", CancellationToken.None)).IsEmpty);
        Assert.True((await service.DescribeDeclarationAsync(snapshot, "M:System.String.Nope", CancellationToken.None)).IsEmpty);
    }
}
