using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Output;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 语法关系图的几何与交互状态：分层布局、命中测试、视口（适应/缩放/平移/定位）。
/// </summary>
/// <remarks>
/// 这几条都是纯计算，出错时表现是「图看着怪但程序不报错」（方框重叠、连线指向空气、
/// 缩放后点不中方框），只能靠几何断言钉住。
/// </remarks>
public sealed class SyntaxGraphLayoutTests
{
    [Fact]
    public void LayoutStacksChildrenOneLevelBelowTheRoot()
    {
        var layout = Build(3);

        Assert.Equal(3, layout.Boxes.Count);
        Assert.Equal(SyntaxGraphLayout.Padding, layout.Boxes[0].Y);
        var childY = SyntaxGraphLayout.Padding + SyntaxGraphLayout.BoxHeight + SyntaxGraphLayout.LevelGap;
        Assert.Equal(childY, layout.Boxes[1].Y);
        Assert.Equal(childY, layout.Boxes[2].Y);
        // 布局已归一化到正象限：最左边永远不会被裁掉。
        Assert.All(layout.Boxes, box => Assert.True(box.X >= SyntaxGraphLayout.Padding - 0.001));
    }

    [Fact]
    public void LayoutGivesEveryNonRootExactlyOneEdgeFromItsParent()
    {
        var layout = Build(4);

        Assert.Equal(3, layout.Edges.Count);
        foreach (var edge in layout.Edges)
        {
            var parent = layout.BoundsOf(edge.ParentRowIndex);
            var child = layout.BoundsOf(edge.ChildRowIndex);
            Assert.True(parent.HasValue);
            Assert.True(child.HasValue);
            Assert.Equal(parent!.Value.Bottom, edge.StartY);
            Assert.Equal(child!.Value.Y, edge.EndY);
            // 折点落在父子之间，连线才不会贴着方框边跑。
            Assert.True(edge.ElbowY > edge.StartY && edge.ElbowY < edge.EndY);
        }
    }

    [Fact]
    public void SiblingsDoNotOverlap()
    {
        var layout = Build(5);

        var atSameLevel = layout.Boxes.Where(box => box.Node.Level == 2).ToArray();
        Assert.True(atSameLevel.Length >= 2, "构造的树里同一层应该至少有 2 个方框。");
        for (var index = 1; index < atSameLevel.Length; index++)
        {
            Assert.True(
                atSameLevel[index].X >= atSameLevel[index - 1].Right,
                $"第 {index} 个方框压在前一个身上了：{atSameLevel[index].X} < {atSameLevel[index - 1].Right}");
        }
    }

    [Fact]
    public void HitTestReturnsTheBoxUnderThePoint()
    {
        var layout = Build(3);
        var target = layout.Boxes[1];

        Assert.True(layout.TryHitTest(target.CenterX, target.Y + (target.Height / 2), out var hit));
        Assert.Equal(target.Node.RowIndex, hit.Node.RowIndex);

        Assert.False(layout.TryHitTest(-100, -100, out _));
    }

    [Fact]
    public void EmptyInputProducesEmptyLayout()
    {
        var layout = SyntaxGraphLayout.Build([]);

        Assert.True(layout.IsEmpty);
        Assert.Empty(layout.Boxes);
        Assert.Equal(0, layout.ExtentWidth);
        Assert.Null(layout.BoundsOf(0));
    }

    [Fact]
    public void NodesWhoseParentIsMissingBecomeRootsInsteadOfBreakingTheEdge()
    {
        // 父节点被折叠掉时，模型会把父指针换成 -1；布局不能因此少画一个方框。
        var layout = SyntaxGraphLayout.Build(
        [
            new SyntaxGraphNode(0, -1, 0, "Root", "detail", SyntaxNodeRole.Node, true, true),
            new SyntaxGraphNode(7, 99, 0, "Orphan", "detail", SyntaxNodeRole.Token, false, false),
        ]);

        Assert.Equal(2, layout.Boxes.Count);
        Assert.Empty(layout.Edges);
    }

    /// <summary>造一棵「根 + 两层」的小树，行号与槽位一致，方便断言。</summary>
    private static SyntaxGraphLayout Build(int count)
    {
        var nodes = new List<SyntaxGraphNode>(count)
        {
            new(0, -1, 0, "CompilationUnitSyntax", "detail", SyntaxNodeRole.Node, true, true),
        };

        for (var index = 1; index < count; index++)
        {
            var level = index <= 2 ? 1 : 2;
            var parent = level == 1 ? 0 : 1;
            nodes.Add(new SyntaxGraphNode(index, parent, level, $"Node{index}", "detail", SyntaxNodeRole.Node, false, false));
        }

        return SyntaxGraphLayout.Build(nodes);
    }
}

/// <summary>
/// 关系图视口：适应窗口、以光标为中心缩放、拖动平移、把方框带回视口。
/// </summary>
public sealed class SyntaxGraphViewportTests
{
    [Fact]
    public void FitCentersHorizontallyAndNeverZoomsInPastOneHundredPercent()
    {
        var viewport = new SyntaxGraphViewport();

        // 内容比视口小：不该放大（放大只会发虚），并水平居中。
        viewport.Fit(200, 100, 800, 600);

        Assert.Equal(1, viewport.Scale);
        Assert.True(viewport.OffsetX > 0);
        Assert.False(viewport.IsUserAdjusted);
    }

    [Fact]
    public void FitShrinksContentThatDoesNotFit()
    {
        var viewport = new SyntaxGraphViewport();

        viewport.Fit(4000, 2000, 800, 600);

        // 超大图不再一路缩到 25%：停在可读下限，配合根节点居中可以继续展开或平移。
        Assert.Equal(SyntaxGraphViewport.FitMinScale, viewport.Scale);
        Assert.True(viewport.Scale < 1.0);
        Assert.InRange(viewport.Scale, SyntaxGraphViewport.MinScale, 1.0);
    }

    [Fact]
    public void ZoomAtKeepsThePointUnderTheCursor()
    {
        var viewport = new SyntaxGraphViewport();
        viewport.Fit(1000, 500, 600, 400);

        var contentX = viewport.ToContentX(300);
        var contentY = viewport.ToContentY(200);
        Assert.True(viewport.ZoomAt(300, 200, 1.5));

        Assert.Equal(contentX, viewport.ToContentX(300), 3);
        Assert.Equal(contentY, viewport.ToContentY(200), 3);
        Assert.True(viewport.IsUserAdjusted);
    }

    [Fact]
    public void ZoomStopsAtTheLimits()
    {
        var viewport = new SyntaxGraphViewport();

        for (var index = 0; index < 40; index++)
        {
            viewport.ZoomAt(0, 0, 1.5);
        }

        Assert.Equal(SyntaxGraphViewport.MaxScale, viewport.Scale, 3);
        Assert.False(viewport.ZoomAt(0, 0, 1.5));
    }

    [Fact]
    public void RevealLeavesVisibleBoxesAloneAndCentersHiddenOnes()
    {
        var viewport = new SyntaxGraphViewport();
        viewport.Fit(400, 200, 400, 200);
        var inside = new SyntaxGraphBox(Item(1), 20, 20, 60, 20);
        var outside = new SyntaxGraphBox(Item(2), 900, 900, 60, 20);

        Assert.False(viewport.Reveal(inside, 400, 200));
        Assert.True(viewport.Reveal(outside, 400, 200));
        // 居中后，方框中心应落在视口中心附近。
        Assert.Equal(200, viewport.ToScreenX(outside.CenterX), 0);
    }

    [Fact]
    public void ResetGoesBackToOneHundredPercent()
    {
        var viewport = new SyntaxGraphViewport();
        viewport.Fit(4000, 2000, 800, 600);
        viewport.PanTo(120, 240);

        viewport.Reset();

        Assert.Equal(1, viewport.Scale);
        Assert.Equal(0, viewport.OffsetX);
        Assert.Equal(0, viewport.OffsetY);
        Assert.True(viewport.IsUserAdjusted);
    }

    private static SyntaxGraphNode Item(int row) =>
        new(row, -1, 0, $"Node{row}", "detail", SyntaxNodeRole.Node, false, false);
}
