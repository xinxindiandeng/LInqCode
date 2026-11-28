using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// HTML 结果格式化器：列怎么选、类型名打在哪、以及折叠能不能在真输出上生效。
/// </summary>
/// <remarks>
/// 这一组盯的是「一眼看不出来」的两件事：①嵌套成员以前**整列消失**（不是隐藏，是数据丢了）；
/// ②折叠要在真格式化输出上验证 —— 只有 <c>data-lp-name</c> 与真实的表格结构对上了，
/// 内核才拼得出 <c>客户 {2}</c> 这种占位，测试里手写的 HTML 太干净、替不了这一步。
/// </remarks>
public sealed class HtmlResultsFormatterTests
{
    private static readonly HtmlResultsFormatter Formatter = new();

    [Fact]
    public void NestedObjectMemberStillGetsItsOwnColumn()
    {
        // 以前 TryGetColumns 只收标量成员：一列「客户」就这么凭空不见了。
        // 现在非标量成员同样成列，值渲染成嵌套表格。
        var html = Format(new[]
        {
            new { Id = 1, Customer = new { Name = "张三", City = "成都" } },
            new { Id = 2, Customer = new { Name = "李四", City = "杭州" } },
        });

        Assert.Contains("<th>Customer</th>", html, StringComparison.Ordinal);
        Assert.Contains("张三", html, StringComparison.Ordinal);
        Assert.Contains("杭州", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TablesCarryTheirTypeName()
    {
        // 折叠成「类型 {n}」要靠这个属性：HTML 里没有第二处写着类型名。
        var html = Format(new { Id = 1, Customer = new { Name = "张三" } });

        Assert.Contains("data-lp-name=\"Customer\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void NestedObjectHeaderUsesTheMemberNameNotTheAnonymousTypeName()
    {
        // 匿名类型的 CLR 名字是 <>f__AnonymousType1`1，印在嵌套表格头上等于给人看乱码；
        // 嵌套成员改用成员名（顶层节点没有成员名，仍用类型名）。
        var html = Format(new { Id = 1, Customer = new { Name = "张三" } });

        Assert.Contains("<th>Customer</th>", html, StringComparison.Ordinal);
        Assert.Contains("data-lp-name=\"Customer\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void CollapsedDumpShowsTypeAndMemberCount()
    {
        var html = Format(new
        {
            Id = 1,
            Customer = new { Name = "张三", Address = new { City = "成都", No = 18 } },
        });

        var collapsed = ResultNesting.Apply(html, 0);

        // 客户的两个成员（Name / Address）→ {2}；地址在第 2 层，跟着一起折掉。
        Assert.Contains("<span class=\"lp-collapsed\" data-lp-nest=\"1\">Customer {2}</span>", collapsed, StringComparison.Ordinal);
        Assert.DoesNotContain("成都", collapsed, StringComparison.Ordinal);
        Assert.Contains("Id", collapsed, StringComparison.Ordinal);
    }

    [Fact]
    public void ListRowsExposeNestedObjectsForCollapsing()
    {
        // 列表里的嵌套对象也要能被折叠：列留下之后，单元格里的表格才进得了折叠算法。
        var html = Format(new[]
        {
            new { Id = 1, Customer = new { Name = "张三" } },
        });

        var collapsed = ResultNesting.Apply(html, 0);

        Assert.Contains("data-lp-nest=\"1\"", collapsed, StringComparison.Ordinal);
        Assert.DoesNotContain("张三", collapsed, StringComparison.Ordinal);
    }

    [Fact]
    public void TopLevelAnonymousObjectHeaderUsesMemberNames()
    {
        // 顶层没有成员名可退：以前的表头印的是 <>f__AnonymousType0`2。
        // 改成一行横表，成员名当表头 —— 与「一组匿名对象」的列头读法一致。
        var html = Format(new { Id = 1, City = "成都" });

        Assert.Contains("<th>Id</th><th>City</th>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("f__AnonymousType", html, StringComparison.Ordinal);
    }

    private static string Format(object? value) =>
        Formatter.Format(new ObjectNodeBuilder().Build(value, new BuildOptions()), FormatOptions.Default);
}
