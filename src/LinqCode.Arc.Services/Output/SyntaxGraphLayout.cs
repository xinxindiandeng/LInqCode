using System.Globalization;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Arc.Services.Output;

/// <summary>关系图中一个方框的语义角色，决定配色。</summary>
public enum SyntaxNodeRole
{
    /// <summary>语法节点（<c>XxxSyntax</c>）。</summary>
    Node,

    /// <summary>标记（关键字、标识符、标点…）。</summary>
    Token,

    /// <summary>琐碎（空白、换行、注释、指令）。</summary>
    Trivia,
}

/// <summary>
/// 关系图的一个节点：可见行 + 最近可见祖先 + 可见层级。
/// 只描述「画什么」，位置由 <see cref="SyntaxGraphLayout"/> 算。
/// </summary>
/// <param name="RowIndex">在完整快照里的行号（含折叠进去的行），回点表格时用它。</param>
/// <param name="ParentRowIndex">最近的<b>可见</b>祖先行号；根为 -1。</param>
/// <param name="Level">在可见链里的层级（0 起）。</param>
/// <param name="Label">方框里显示的字（超长已截断）。</param>
/// <param name="Detail">悬停提示：种类 · 属性 · 区间 · 文本。</param>
/// <param name="Role">节点 / 标记 / 琐碎。</param>
/// <param name="HasChildren">有子节点：方框右侧要留展开位。</param>
/// <param name="IsExpanded">当前展开（决定要不要画折叠三角）。</param>
public sealed record SyntaxGraphNode(
    int RowIndex,
    int ParentRowIndex,
    int Level,
    string Label,
    string Detail,
    SyntaxNodeRole Role,
    bool HasChildren,
    bool IsExpanded)
{
    /// <summary>方框标签最大字符数，超出以省略号截断（完整内容在悬停提示里）。</summary>
    public const int MaxLabelLength = 26;

    public static SyntaxGraphNode From(SyntaxRow row, int parentRowIndex, int level, bool isExpanded) => new(
        row.Index,
        parentRowIndex,
        level,
        LabelFor(row),
        DetailFor(row),
        RoleOf(row),
        row.HasChildren,
        isExpanded);

    public static SyntaxNodeRole RoleOf(SyntaxRow row) => row.IsTrivia
        ? SyntaxNodeRole.Trivia
        : row.IsToken
            ? SyntaxNodeRole.Token
            : SyntaxNodeRole.Node;

    /// <summary>
    /// 节点用类型名（<c>CompilationUnitSyntax</c>）；标记优先显示源码文本（<c>void</c>、<c>Main</c>、<c>{</c>），
    /// 这样图和源码的对应关系比一串 <c>*Token</c> 更好认；琐碎去掉 <c>Trivia</c> 后缀让方框更窄。
    /// </summary>
    private static string LabelFor(SyntaxRow row)
    {
        var label = row switch
        {
            { IsToken: true, Text.Length: > 0 } => row.Text,
            { IsTrivia: true } => TriviaLabel(row),
            _ => row.DisplayKind,
        };

        // 标记的文本可能是带换行的字面量（逐字字符串），先压成单行再截断，
        // 否则方框里会出现一条空白 —— 控件不画换行。
        label = SingleLine(label);

        return label.Length <= MaxLabelLength
            ? label
            : string.Concat(label.AsSpan(0, MaxLabelLength - 1), "…");
    }

    private static string TriviaLabel(SyntaxRow row)
    {
        const string suffix = "Trivia";
        var kind = row.DisplayKind;
        return kind.EndsWith(suffix, StringComparison.Ordinal) && kind.Length > suffix.Length
            ? kind[..^suffix.Length]
            : kind;
    }

    private static string DetailFor(SyntaxRow row)
    {
        var span = string.Create(CultureInfo.InvariantCulture, $"[{row.Start}..{row.End}]");
        var text = row.Text.Length > 0 ? $"  {SingleLine(row.Text)}" : string.Empty;
        var property = row.PropertyName.Length > 0 ? $" · {row.PropertyName}" : string.Empty;
        return $"{row.DisplayKind}{property} · {span}{text}";
    }

    private static string SingleLine(string text) =>
        text.Contains('\n') || text.Contains('\r')
            ? text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ')
            : text;
}

/// <summary>关系图中的一个方框：语义节点 + 内容坐标下的矩形。</summary>
/// <param name="Node">这一格画的是谁。</param>
/// <param name="X">左边界（内容坐标）。</param>
/// <param name="Y">上边界。</param>
/// <param name="Width">宽。</param>
/// <param name="Height">高。</param>
public readonly record struct SyntaxGraphBox(SyntaxGraphNode Node, double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CenterX => X + (Width / 2);

    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>关系图中的一条父子连线：父底边中点 → 折点 → 子顶边中点。</summary>
public readonly record struct SyntaxGraphEdge(
    int ParentRowIndex,
    int ChildRowIndex,
    double StartX,
    double StartY,
    double EndX,
    double EndY)
{
    /// <summary>拐弯处的纵坐标，取父子框之间的中点。</summary>
    public double ElbowY => (StartY + EndY) / 2;
}

/// <summary>
/// 自顶向下的分层树布局（简化版 tidy tree）：
/// 先自底向上累计每棵子树需要的宽度，再自顶向下把子节点顺序排进父节点的横向区间，
/// 父方框居中于其子节点整体之上。纯几何计算，可在无窗口环境下单测。
/// </summary>
/// <remarks>
/// 全部用 <see cref="double"/> 与自制的小结构，不引任何界面库：
/// 这一层要能被服务层单测直接构造（Avalonia 的 <c>Rect</c>/<c>Size</c> 在 <c>LinqCode.Arc</c> 里才有）。
/// </remarks>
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
        double extentWidth,
        double extentHeight,
        int rootRowIndex)
    {
        _slotByRow = slotByRow;
        _boxes = boxes;
        _edges = edges;
        ExtentWidth = extentWidth;
        ExtentHeight = extentHeight;
        RootRowIndex = rootRowIndex;
    }

    public static SyntaxGraphLayout Empty { get; } = new([], [], [], 0, 0, -1);

    public IReadOnlyList<SyntaxGraphBox> Boxes => _boxes;

    public IReadOnlyList<SyntaxGraphEdge> Edges => _edges;

    /// <summary>内容区尺寸（已含左右上下留白），视口据此做「适应窗口」。</summary>
    public double ExtentWidth { get; }

    public double ExtentHeight { get; }

    public int RootRowIndex { get; }

    public bool IsEmpty => _boxes.Length == 0;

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

    /// <summary>某一行对应的方框；不在图上（被折叠/被过滤）返回 <c>null</c>。</summary>
    public SyntaxGraphBox? BoundsOf(int rowIndex) =>
        _slotByRow.TryGetValue(rowIndex, out var slot) ? _boxes[slot] : null;

    /// <summary>命中测试：从后往前找（后画的在上层），与绘制顺序相反。</summary>
    public bool TryHitTest(double x, double y, out SyntaxGraphBox hit)
    {
        for (var slot = _boxes.Length - 1; slot >= 0; slot--)
        {
            if (_boxes[slot].Contains(x, y))
            {
                hit = _boxes[slot];
                return true;
            }
        }

        hit = default;
        return false;
    }

    /// <summary>按等宽字体估算方框宽度：左右各 6px 内边距 + 每字符 6.7px。</summary>
    public static double MeasureWidth(string label) =>
        Math.Clamp(12 + (label.Length * CharWidth), MinBoxWidth, MaxBoxWidth);
}
