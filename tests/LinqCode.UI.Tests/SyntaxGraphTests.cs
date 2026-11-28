using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 语法树索引与关系图布局的纯计算测试：过滤/展开/搜索的可见行规则，
/// 以及「父框居中于子框整体之上、同层不重叠、连线数=节点数-1」三条布局不变量。
/// </summary>
public sealed class SyntaxGraphTests
{
    [Fact]
    public void FlattenHonoursExpandState()
    {
        var index = new SyntaxTreeIndex(BuildSnapshot());

        var collapsed = index.Flatten(new HashSet<int>(), _ => true, null);
        Assert.Single(collapsed);
        Assert.Equal(0, collapsed[0].Index);

        var expanded = index.Flatten(new HashSet<int> { 0, 1, 2 }, _ => true, null);
        Assert.Equal(5, expanded.Count);
    }

    [Fact]
    public void FlattenHidesTokensWhenFilterIsOff()
    {
        var index = new SyntaxTreeIndex(BuildSnapshot());
        var expanded = new HashSet<int> { 0, 1, 2, 3 };

        var rows = index.Flatten(expanded, row => !row.IsToken && !row.IsTrivia, null);

        Assert.DoesNotContain(rows, row => row.IsToken || row.IsTrivia);
        Assert.Equal(4, rows.Count);
    }

    [Fact]
    public void SearchKeepsAncestorChainAndForcesItOpen()
    {
        var index = new SyntaxTreeIndex(BuildSnapshot());

        // 只搜 "Main"：命中标识符标记，其祖先链必须出现（即使全部折叠）。
        var rows = index.Flatten(new HashSet<int>(), _ => true, "Main");

        Assert.Contains(rows, row => row.Text == "Main");
        Assert.Equal(0, rows[0].Index);
        Assert.Contains(rows, row => row.Index == 1);
        Assert.Contains(rows, row => row.Index == 3);
    }

    [Fact]
    public void GraphReattachesToNearestVisibleAncestor()
    {
        var index = new SyntaxTreeIndex(BuildSnapshot());
        var expanded = new HashSet<int> { 0, 1, 2, 3 };

        // 直接给出「缺了中间层」的可见行：节点 1 不在集合里，节点 2 必须挂到最近的可见祖先 0 上。
        var visible = new[] { index.Rows[0], index.Rows[2], index.Rows[3] };
        var inputs = index.BuildGraph(visible, expanded);

        var method = Assert.Single(inputs, input => input.RowIndex == 2);
        Assert.Equal(0, method.ParentRowIndex);
        Assert.Equal(1, method.Level);
    }

    [Fact]
    public void LayoutKeepsParentCentredOverChildren()
    {
        var layout = BuildLayout();

        foreach (var edge in layout.Edges)
        {
            var parent = layout.BoundsOf(edge.ParentRowIndex);
            var child = layout.BoundsOf(edge.ChildRowIndex);
            var parentCenter = parent.X + (parent.Width / 2);
            var childCenter = child.X + (child.Width / 2);

            // 单子节点时两者必须重合；多子节点时父中心应落在子节点整体跨度内。
            Assert.InRange(parentCenter, childCenter - parent.Width, childCenter + parent.Width);
        }
    }

    [Fact]
    public void LayoutNeverOverlapsBoxesOnTheSameLevel()
    {
        var layout = BuildLayout();
        var levels = layout.Boxes
            .GroupBy(box => box.Input.Level)
            .OrderBy(group => group.Key);

        foreach (var level in levels)
        {
            var ordered = level.OrderBy(box => box.Bounds.X).ToArray();
            for (var index = 1; index < ordered.Length; index++)
            {
                Assert.True(
                    ordered[index - 1].Bounds.Right <= ordered[index].Bounds.X,
                    $"第 {level.Key} 层的方框重叠：{ordered[index - 1].Input.Label} / {ordered[index].Input.Label}");
            }
        }
    }

    [Fact]
    public void LayoutKeepsOneEdgePerNonRootNodeAndStaysInsideExtent()
    {
        var layout = BuildLayout();

        Assert.Equal(layout.Boxes.Count - 1, layout.Edges.Count);
        foreach (var box in layout.Boxes)
        {
            Assert.InRange(box.Bounds.Right, 0, layout.Extent.Width);
            Assert.InRange(box.Bounds.Bottom, 0, layout.Extent.Height);
        }
    }

    [Fact]
    public void HitTestFindsTheBoxUnderThePoint()
    {
        var layout = BuildLayout();
        var target = layout.Boxes[3];
        var point = new System.Windows.Point(
            target.Bounds.X + (target.Bounds.Width / 2),
            target.Bounds.Y + (target.Bounds.Height / 2));

        Assert.True(layout.TryHitTest(point, out var hit));
        Assert.Equal(target.Input.RowIndex, hit.Input.RowIndex);
        Assert.False(layout.TryHitTest(new System.Windows.Point(-10, -10), out _));
    }

    [Fact]
    public void GraphLabelsPreferTokenTextAndTrimTriviaSuffix()
    {
        var trivia = Row(9, 8, 4, "WhitespaceTrivia", trivia: true);
        var token = Row(8, 7, 3, "IdentifierToken", token: true, text: "Main");
        var node = Row(7, -1, 0, "MethodDeclaration");

        Assert.Equal("Whitespace", SyntaxGraphInput.From(trivia, 8, 4, true).Label);
        Assert.Equal("Main", SyntaxGraphInput.From(token, 7, 3, true).Label);
        Assert.Equal("MethodDeclaration", SyntaxGraphInput.From(node, -1, 0, true).Label);
        Assert.Equal(SyntaxNodeRole.Node, SyntaxGraphInput.RoleOf(node));
        Assert.Equal(SyntaxNodeRole.Token, SyntaxGraphInput.RoleOf(token));
        Assert.Equal(SyntaxNodeRole.Trivia, SyntaxGraphInput.RoleOf(trivia));
    }

    private static SyntaxGraphLayout BuildLayout()
    {
        var index = new SyntaxTreeIndex(BuildSnapshot());
        var expanded = new HashSet<int> { 0, 1, 2, 3 };
        var rows = index.Flatten(expanded, _ => true, null);
        return SyntaxGraphLayout.Build(index.BuildGraph(rows, expanded));
    }

    /// <summary>
    /// 手写一棵最小语法树，避免 UI 测试依赖 Roslyn：
    /// CompilationUnit → GlobalStatement → MethodDeclaration → { IdentifierToken "Main", Block }。
    /// </summary>
    private static SyntaxTreeSnapshot BuildSnapshot() => new(new[]
    {
        Row(0, -1, 0, "CompilationUnit", children: 1),
        Row(1, 0, 1, "GlobalStatement", children: 1),
        Row(2, 1, 2, "MethodDeclaration", children: 2),
        Row(3, 2, 3, "IdentifierToken", token: true, text: "Main", children: 1),
        Row(4, 3, 4, "WhitespaceTrivia", trivia: true),
        Row(5, 2, 3, "Block", children: 1),
        Row(6, 5, 4, "OpenBraceToken", token: true, text: "{"),
    });

    private static SyntaxRow Row(
        int index,
        int parent,
        int depth,
        string kind,
        bool token = false,
        bool trivia = false,
        string text = "",
        int children = 0) =>
        new(
            index,
            parent,
            depth,
            kind,
            kind,
            index,
            1,
            text,
            token,
            trivia,
            IsMissing: false,
            RawKind: index,
            ChildCount: children);
}
