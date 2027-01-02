using System.Diagnostics;
using LinqCode.Core.Results;
using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 规模增长时的复杂度与内存护栏：给足够大的输入（十万节点、8 MB 文本）卡绝对上限。
/// </summary>
/// <remarks>
/// 这里不测「快不快」，只测「会不会随规模塌方」：平方级实现在这一档输入下必然超时，
/// 未做上限的结果构建必然把内存吃光。上限按量级写，CI 慢机不会误伤。
/// </remarks>
public sealed class AlgorithmScalabilityTests
{
    private const int MegabytePatternCount = 1_000_000; // "abcdefgh" × 100 万 = 8 MB

    [Fact]
    public void BuildingALargeGraphStaysLinearAndWithinBudget()
    {
        const int count = 100_000;
        var items = Enumerable.Range(0, count).Select(index => new Item { Name = "item-" + index }).ToArray();
        var options = new BuildOptions { MaxElements = count, MaxNodes = 1_000_000 };
        var builder = new ObjectNodeBuilder();
        builder.Build(items, options); // 预热：先填上按类型缓存的反射结果

        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var stopwatch = Stopwatch.StartNew();
        var node = builder.Build(items, options);
        stopwatch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

        Assert.Equal(count, Assert.IsType<ListNode>(node).Items.Count);
        // ponytail: 平方级（每加一个节点重扫已建节点）在 10 万这一档要 10^10 次操作，10 s 挡得住；
        // 分配按「≈5 KB/节点」卡，实测每节点只有几百字节，翻倍演进也不会误报。
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"10 万节点耗时 {stopwatch.ElapsedMilliseconds} ms，超过 10 s");
        Assert.True(allocated < 512L * 1024 * 1024, $"10 万节点分配 {allocated / 1024} KB，超过 512 MB");
    }

    [Fact]
    public void HugeResultIsCappedInsteadOfExhaustingMemory()
    {
        var items = new int[2_000_000];
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var stopwatch = Stopwatch.StartNew();
        var node = new ObjectNodeBuilder().Build(items, new BuildOptions());
        stopwatch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

        var list = Assert.IsType<ListNode>(node);
        Assert.Equal(2_000_000, list.TotalCount);
        // 默认 MaxElements=1000：200 万个元素也只建 1000 个节点，剩下的只报总数。
        Assert.True(list.Items.Count <= 1000, $"未按 MaxElements 截断，建了 {list.Items.Count} 个节点");
        // ponytail: 上限按「2 s / 128 MB」写，拦的是「先把 200 万个元素全建成节点再截断」这种写法。
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"200 万元素耗时 {stopwatch.ElapsedMilliseconds} ms，超过 2 s");
        Assert.True(allocated < 128L * 1024 * 1024, $"200 万元素分配 {allocated / 1024} KB，超过 128 MB");
    }

    [Fact]
    public void LiteralSearchStaysLinearOnMegabyteDocuments()
    {
        var text = string.Concat(Enumerable.Repeat("abcdefgh", MegabytePatternCount));
        var stopwatch = Stopwatch.StartNew();
        var matches = TextSearch.FindAll(text, "efg", new TextSearchOptions(MatchCase: true));
        stopwatch.Stop();

        // 每 8 个字符一处 efg；平方级实现（每命中回扫全文）在这一档是 10^12 次比较，必然超时。
        Assert.Equal(MegabytePatternCount, matches.Count);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"8 MB 文本找 100 万处耗时 {stopwatch.ElapsedMilliseconds} ms，超过 5 s");
    }

    [Fact]
    public void ReplaceAllStaysLinearOnMegabyteDocuments()
    {
        var text = string.Concat(Enumerable.Repeat("abcdefgh", MegabytePatternCount));
        var stopwatch = Stopwatch.StartNew();
        var result = TextSearch.ReplaceAll(text, "efg", "X", new TextSearchOptions(MatchCase: true));
        stopwatch.Stop();

        Assert.Equal(MegabytePatternCount, result.Count);
        Assert.Equal(text.Length - 2 * MegabytePatternCount, result.Text.Length);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"8 MB 文本替换 100 万处耗时 {stopwatch.ElapsedMilliseconds} ms，超过 5 s");
    }

    private sealed class Item
    {
        public string Name { get; init; } = "item";
    }
}
