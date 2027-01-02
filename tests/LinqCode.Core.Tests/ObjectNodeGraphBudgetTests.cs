using System.Diagnostics;
using LinqCode.Core.Results;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 对象图构建的边界与资源预算：循环引用、深度上限、节点上限、超长字符串，外加并发与分配/耗时上限。
/// </summary>
/// <remarks>
/// 预算按「上限」写而不是按「目标」写：CI 机器可能慢一个数量级，这里只拦量级回退
/// （例如某天改成每个成员都重新反射、分配翻十倍），不做精确基准。
/// </remarks>
public sealed class ObjectNodeGraphBudgetTests
{
    [Fact]
    public void CyclicGraphTerminatesAndMarksTheBackEdge()
    {
        var root = new Node();
        root.Next = root;

        var node = new ObjectNodeBuilder().Build(root, new BuildOptions());

        Assert.Contains(Enumerate(node), child => child.IsCircular);
    }

    [Fact]
    public void DepthLimitProducesTruncationNote()
    {
        var root = new Node();
        var current = root;
        for (var index = 0; index < 40; index++)
        {
            current.Next = new Node();
            current = current.Next;
        }

        var node = new ObjectNodeBuilder().Build(root, new BuildOptions { MaxDepth = 5 });

        var truncated = Enumerate(node).First(child => child.IsTruncated);
        Assert.Contains("最大深度 5", truncated.TruncationNote!, StringComparison.Ordinal);
    }

    [Fact]
    public void NodeBudgetCapsWideGraphs()
    {
        var data = Enumerable.Range(0, 400).ToArray();

        var node = new ObjectNodeBuilder().Build(data, new BuildOptions { MaxNodes = 10 });

        Assert.Contains(
            Enumerate(node),
            child => child.IsTruncated && child.TruncationNote!.Contains("节点上限", StringComparison.Ordinal));
    }

    [Fact]
    public void OverlongStringIsClampedAndExplainsItself()
    {
        var node = new ObjectNodeBuilder().Build(new string('x', 5000), new BuildOptions { MaxStringLength = 100 });

        var scalar = Assert.IsType<ScalarNode>(node);
        Assert.StartsWith(new string('x', 100), scalar.Text, StringComparison.Ordinal);
        Assert.Contains("已截断", scalar.Text, StringComparison.Ordinal);
        Assert.Contains("5000", scalar.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void CycleDetectionCanBeTurnedOffWithoutHanging()
    {
        var root = new Node();
        root.Next = root;

        var node = new ObjectNodeBuilder().Build(root, new BuildOptions { DetectCycles = false, MaxDepth = 8 });

        // 关掉环检测就不再标记，但仍必须受深度上限保护：不崩、不停不下来。
        Assert.DoesNotContain(Enumerate(node), child => child.IsCircular);
        Assert.Contains(Enumerate(node), child => child.IsTruncated);
    }

    [Fact]
    public async Task ParallelBuildsOfTheSameGraphAgree()
    {
        var data = Enumerable.Range(0, 200).Select(_ => new Node()).ToArray();
        var builder = new ObjectNodeBuilder();
        var sizes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            var counts = new int[10];
            for (var index = 0; index < counts.Length; index++)
            {
                counts[index] = Enumerate(builder.Build(data, new BuildOptions())).Count();
            }

            return counts.Distinct().Count();
        })));

        // 共享的成员缓存（ConditionalWeakTable）在并发下必须给出同一棵树的大小。
        Assert.All(sizes, distinct => Assert.Equal(1, distinct));
    }

    [Fact]
    public void WideGraphStaysWithinAllocationAndLatencyCeiling()
    {
        var data = Enumerable.Range(0, 5000).Select(index => new Node { Name = "item-" + index }).ToArray();
        var builder = new ObjectNodeBuilder();
        // 这条测的是「构建 5000 个节点的成本」，所以把元素上限抬到 5000 以上，别让截断盖住预算。
        var options = new BuildOptions { MaxElements = 6000 };

        builder.Build(data, options); // 预热：先填上反射缓存，测的是稳态而不是首次反射

        var before = GC.GetTotalAllocatedBytes(precise: true);
        var stopwatch = Stopwatch.StartNew();
        var node = builder.Build(data, options);
        stopwatch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(5000, Assert.IsType<ListNode>(node).Items.Count);
        // ponytail: 天花板按「≈10 KB/节点」「5 s」定，比实测宽两个数量级；只拦量级回退。
        Assert.True(allocated < 64L * 1024 * 1024, $"5000 节点分配 {allocated / 1024} KB，超过 64 MB 上限");
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"5000 节点耗时 {stopwatch.ElapsedMilliseconds} ms，超过 5 s 上限");
    }

    [Fact]
    public void RepeatedBuildsDoNotRetainGraphs()
    {
        var builder = new ObjectNodeBuilder();
        var options = new BuildOptions { MaxElements = 6000 };
        var data = Enumerable.Range(0, 5000).Select(index => new Node { Name = "item-" + index }).ToArray();
        builder.Build(data, options); // 预热：先填上反射缓存，测的是稳态

        var pauseBefore = GC.GetTotalPauseDuration();
        var weakTrees = new List<WeakReference>(8);
        for (var round = 0; round < 100; round++)
        {
            var tree = builder.Build(data, options);
            if (round % 10 == 0)
            {
                weakTrees.Add(new WeakReference(tree));
            }
        }

        var pause = GC.GetTotalPauseDuration() - pauseBefore;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

        // 不用「堆差值」判留存：同进程里并行跑的其它测试类也会算进去（macOS 上就误报过一次 33 MB）。
        // 可达性才是要证的东西 —— builder 若缓存了结果树，这些 WeakReference 就会活着。
        // ponytail: 没有按类型拆分留存，要那份明细得上 dotnet-gcdump。
        Assert.All(weakTrees, weak => Assert.False(weak.IsAlive, "构建出的结果树被缓存在 builder 里，回收不掉"));
        Assert.True(
            pause < TimeSpan.FromSeconds(2),
            $"100 次构建累计 GC 暂停 {pause.TotalMilliseconds:F0} ms，超过 2 s 上限");
    }

    /// <summary>深度优先遍历整棵树（列表看 Items，对象看 Members）。</summary>
    private static IEnumerable<ObjectNode> Enumerate(ObjectNode root)
    {
        var stack = new Stack<ObjectNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            foreach (var child in Children(node))
            {
                stack.Push(child);
            }
        }
    }

    private static IEnumerable<ObjectNode> Children(ObjectNode node) =>
        node switch
        {
            ListNode list => list.Items,
            _ => node.Members,
        };

    private sealed class Node
    {
        public string Name { get; init; } = "node";

        public Node? Next { get; set; }
    }
}
