using System.Windows;

namespace LinqCode.UI.Results;

/// <summary>关系图中的一个方框：语义输入 + 内容坐标下的矩形。</summary>
public readonly record struct SyntaxGraphBox(SyntaxGraphInput Input, Rect Bounds);

/// <summary>关系图中的一条父子连线：父底边中点 → 折点 → 子顶边中点。</summary>
public readonly record struct SyntaxGraphEdge(int ParentRowIndex, int ChildRowIndex, Point Start, Point End)
{
    /// <summary>拐弯处的纵坐标，取父子框之间的中点。</summary>
    public double ElbowY => (Start.Y + End.Y) / 2;
}

/// <summary>
/// 自顶向下的分层树布局（简化版 tidy tree）：
/// 先自底向上累计每棵子树需要的宽度，再自顶向下把子节点顺序排进父节点的横向区间，
/// 父方框居中于其子节点整体之上。纯几何计算，可在无窗口环境下单测。
/// </summary>
public sealed class SyntaxGraphLayout
{
    public const double BoxHeight = 20;
    public const double LevelGap = 24;
    public const double SiblingGap = 10;
    public const double CharWidth = 6.7;
    public const double MinBoxWidth = 44;
    public const double MaxBoxWidth = 232;
    public const double Padding = 28;

    private readonly Dictionary<int, int> _slotByRow;
    private readonly SyntaxGraphBox[] _boxes;
    private readonly SyntaxGraphEdge[] _edges;

    private SyntaxGraphLayout(
        Dictionary<int, int> slotByRow,
        SyntaxGraphBox[] boxes,
        SyntaxGraphEdge[] edges,
        Size extent,
        int rootRowIndex)
    {
        _slotByRow = slotByRow;
        _boxes = boxes;
        _edges = edges;
        Extent = extent;
        RootRowIndex = rootRowIndex;
    }

    public static SyntaxGraphLayout Empty { get; } = new([], [], [], new Size(0, 0), -1);

    public IReadOnlyList<SyntaxGraphBox> Boxes => _boxes;

    public IReadOnlyList<SyntaxGraphEdge> Edges => _edges;

    public Size Extent { get; }

    public int RootRowIndex { get; }

    public bool IsEmpty => _boxes.Length == 0;

    /// <param name="measure">标签宽度测量；视图传入按真实字体测量的结果，测试可用默认估算。</param>
    public static SyntaxGraphLayout Build(
        IReadOnlyList<SyntaxGraphInput> inputs,
        Func<string, double>? measure = null)
    {
        var measureLabel = measure ?? MeasureWidth;
        if (inputs.Count == 0)
        {
            return Empty;
        }

        var count = inputs.Count;
        var slotByRow = new Dictionary<int, int>(count);
        for (var slot = 0; slot < count; slot++)
        {
            slotByRow[inputs[slot].RowIndex] = slot;
        }

        var children = new List<int>[count];
        var roots = new List<int>(4);
        for (var slot = 0; slot < count; slot++)
        {
            children[slot] = [];
        }

        for (var slot = 0; slot < count; slot++)
        {
            if (slotByRow.TryGetValue(inputs[slot].ParentRowIndex, out var parent) && parent != slot)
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
            boxWidths[slot] = measureLabel(inputs[slot].Label);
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
            var top = Padding + (inputs[slot].Level * (BoxHeight + LevelGap));
            var rect = new Rect(lefts[slot], top, boxWidths[slot], BoxHeight);
            boxes[slot] = new SyntaxGraphBox(inputs[slot], rect);
            minLeft = Math.Min(minLeft, rect.Left);
            maxRight = Math.Max(maxRight, rect.Right);
            maxBottom = Math.Max(maxBottom, rect.Bottom);
        }

        // 归一化到正象限：最左侧方框贴着 Padding，方便视图直接当滚动内容使用。
        var shift = Padding - minLeft;
        var rootSet = new HashSet<int>(roots);
        var edges = new List<SyntaxGraphEdge>(count);
        for (var slot = 0; slot < count; slot++)
        {
            var box = boxes[slot];
            var moved = new Rect(box.Bounds.X + shift, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height);
            boxes[slot] = box with { Bounds = moved };
            if (rootSet.Contains(slot))
            {
                continue;
            }

            var parent = boxes[slotByRow[inputs[slot].ParentRowIndex]];
            edges.Add(new SyntaxGraphEdge(
                parent.Input.RowIndex,
                box.Input.RowIndex,
                new Point(parent.Bounds.X + (parent.Bounds.Width / 2), parent.Bounds.Bottom),
                new Point(moved.X + (moved.Width / 2), moved.Top)));
        }

        return new SyntaxGraphLayout(
            slotByRow,
            boxes,
            [.. edges],
            new Size(maxRight - minLeft + (Padding * 2), maxBottom + Padding),
            boxes[0].Input.RowIndex);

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

    public Rect BoundsOf(int rowIndex) =>
        _slotByRow.TryGetValue(rowIndex, out var slot) ? _boxes[slot].Bounds : Rect.Empty;

    public bool TryHitTest(Point content, out SyntaxGraphBox hit)
    {
        for (var slot = _boxes.Length - 1; slot >= 0; slot--)
        {
            if (_boxes[slot].Bounds.Contains(content))
            {
                hit = _boxes[slot];
                return true;
            }
        }

        hit = default;
        return false;
    }

    /// <summary>按等宽字体估算方框宽度：左右各 6px 内边距 + 每字符 6.4px。</summary>
    public static double MeasureWidth(string label) =>
        Math.Clamp(12 + (label.Length * CharWidth), MinBoxWidth, MaxBoxWidth);
}
