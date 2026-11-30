using System.Globalization;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Arc.Services.Output;

public sealed partial class SyntaxGraphLayout
{
    // 布局算法：按行分槽、父子连线、根节点定位。改间距常量要连着这里一起看。
    /// <param name="nodes">可见行（先序）。父指针已换成「最近可见祖先」，可以有不存在的父（根）。</param>
    /// <param name="measure">标签宽度测量；控件传按真实字体测出的值，测试可用默认估算。</param>
    public static SyntaxGraphLayout Build(
        IReadOnlyList<SyntaxGraphNode> nodes,
        Func<string, double>? measure = null)
    {
        var measureLabel = measure ?? MeasureWidth;
        if (nodes.Count == 0)
        {
            return Empty;
        }

        var count = nodes.Count;
        var slotByRow = new Dictionary<int, int>(count);
        for (var slot = 0; slot < count; slot++)
        {
            slotByRow[nodes[slot].RowIndex] = slot;
        }

        var children = new List<int>[count];
        var roots = new List<int>(4);
        for (var slot = 0; slot < count; slot++)
        {
            children[slot] = [];
        }

        for (var slot = 0; slot < count; slot++)
        {
            if (slotByRow.TryGetValue(nodes[slot].ParentRowIndex, out var parent) && parent != slot)
            {
                children[parent].Add(slot);
            }
            else
            {
                roots.Add(slot);
            }
        }

        if (roots.Count == 0)
        {
            roots.Add(0);
        }

        var boxWidths = new double[count];
        for (var slot = 0; slot < count; slot++)
        {
            boxWidths[slot] = measureLabel(nodes[slot].Label);
        }

        // 先序输入保证子槽位总在父槽位之后，倒序即可累计子树宽度。
        var subtree = new double[count];
        var childSpans = new double[count];
        for (var slot = count - 1; slot >= 0; slot--)
        {
            var sum = 0.0;
            var list = children[slot];
            for (var index = 0; index < list.Count; index++)
            {
                if (index > 0)
                {
                    sum += SiblingGap;
                }

                sum += subtree[list[index]];
            }

            childSpans[slot] = sum;
            subtree[slot] = Math.Max(boxWidths[slot], sum);
        }

        var lefts = new double[count];
        var cursor = 0.0;
        foreach (var root in roots)
        {
            Place(root, cursor);
            cursor += subtree[root] + SiblingGap;
        }

        var boxes = new SyntaxGraphBox[count];
        var minLeft = double.MaxValue;
        var maxRight = double.MinValue;
        var maxBottom = 0.0;
        for (var slot = 0; slot < count; slot++)
        {
            var top = Padding + (nodes[slot].Level * (BoxHeight + LevelGap));
            var box = new SyntaxGraphBox(nodes[slot], lefts[slot], top, boxWidths[slot], BoxHeight);
            boxes[slot] = box;
            minLeft = Math.Min(minLeft, box.X);
            maxRight = Math.Max(maxRight, box.Right);
            maxBottom = Math.Max(maxBottom, box.Bottom);
        }

        // 归一化到正象限：最左侧方框贴着 Padding，控件可以直接把内容当滚动区用。
        var shift = Padding - minLeft;
        var rootSet = new HashSet<int>(roots);
        var edges = new List<SyntaxGraphEdge>(count);
        for (var slot = 0; slot < count; slot++)
        {
            var box = boxes[slot];
            boxes[slot] = box with { X = box.X + shift };
            if (rootSet.Contains(slot))
            {
                continue;
            }

            var parent = boxes[slotByRow[nodes[slot].ParentRowIndex]];
            edges.Add(new SyntaxGraphEdge(
                parent.Node.RowIndex,
                box.Node.RowIndex,
                parent.CenterX,
                parent.Bottom,
                boxes[slot].CenterX,
                boxes[slot].Y));
        }

        return new SyntaxGraphLayout(
            slotByRow,
            boxes,
            [.. edges],
            maxRight - minLeft + (Padding * 2),
            maxBottom + Padding,
            boxes[0].Node.RowIndex);

        void Place(int slot, double left)
        {
            // 父方框对准「子节点整体」的中心：子节点块先在自己的带宽里居中，
            // 否则单子节点的长链会一路向左漂，连线变成横穿全图的折线。
            lefts[slot] = left + ((subtree[slot] - boxWidths[slot]) / 2);
            var childCursor = left + ((subtree[slot] - childSpans[slot]) / 2);
            foreach (var child in children[slot])
            {
                Place(child, childCursor);
                childCursor += subtree[child] + SiblingGap;
            }
        }
    }
}
