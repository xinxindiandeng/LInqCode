using System.Globalization;

namespace LinqCode.Core.Charts;

/// <summary>图例的一项：文字、颜色号、命中矩形。</summary>
/// <remarks>
/// 图例的<b>位置</b>由内核排（<see cref="ChartLegend.Arrange"/>），绘制端只按矩形落笔。
/// 这样做有三个连带好处：图例永远落在绘图区让出的带子里（不会压到图元）、
/// 点击命中与画面完全一致（同一个矩形）、两端不可能排成两种换行。
/// </remarks>
public sealed record ChartLegendItem(int SeriesIndex, string Text, double? Percent, bool Hidden, ChartRect Rect)
{
    /// <summary>色块左上角。</summary>
    public double SwatchX => Rect.X;

    /// <summary>色块上沿：行高 14、色块 9，上下各留 2.5。</summary>
    public double SwatchY => Rect.Y + 2.5;

    /// <summary>文字左端。</summary>
    public double TextX => Rect.X + ChartLegend.TextOffset;

    /// <summary>文字基线（<see cref="IChartCanvas.DrawText"/> 的 y 就是基线）。</summary>
    public double BaselineY => Rect.Y + 11;
}

/// <summary>
/// 图例排布：把「有哪些条目」变成一个一个矩形。
/// </summary>
/// <remarks>
/// 排布规则只有一条但很容易写歪：<b>自底向上、从左往右、放不下就换到上一行</b>。
/// 之所以自底向上而不是自上向下，是因为图例贴画布底边，先钉住底边再往上长，
/// 行数变化时只有绘图区变矮，图例本身不会整体跳动。
/// </remarks>
public static class ChartLegend
{
    /// <summary>一行的高度（含色块与上下留白）。</summary>
    public const double RowHeight = 14;

    /// <summary>色块边长。</summary>
    public const double SwatchSize = 9;

    /// <summary>文字相对色块左侧的偏移。</summary>
    public const double TextOffset = 13;

    /// <summary>右边距：最后一项不贴画布右沿。</summary>
    private const double RightMargin = 8;

    private const double BottomMargin = 6;

    /// <summary>图例条目的名字里，带百分比时最多显示几个字（再长就换行，宁短不挤）。</summary>
    private const int NameCharsWithPercent = 10;

    /// <summary>不带百分比时最多显示几个字。</summary>
    private const int NameChars = 12;

    /// <summary>
    /// 排布图例。<paramref name="bottom"/> 是第一行的基线位置来源（通常取 <c>canvas.Bottom - 6</c>）。
    /// </summary>
    /// <param name="entries">条目：文字、颜色号、可选的百分比（饼图与漏斗才有）。</param>
    /// <param name="canvasWidth">画布宽度，用来判断要不要换行。</param>
    /// <param name="left">左起点：与绘图区左边对齐，笛卡尔图是刻度区右侧，极坐标图是 16。</param>
    /// <param name="bottom">第一行所在行的底边。</param>
    /// <param name="hidden">被隐藏的条目标记（灰化用，不影响排布）。</param>
    public static IReadOnlyList<ChartLegendItem> Arrange(
        IReadOnlyList<(string Text, int Index, double? Percent)> entries,
        double canvasWidth,
        double left,
        double bottom,
        IReadOnlySet<int>? hidden = null)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var items = new List<ChartLegendItem>(entries.Count);
        var x = left;
        var top = bottom - RowHeight;

        foreach (var (name, index, percent) in entries)
        {
            var text = Format(name, percent);
            var width = ChartSvg.EstimateWidth(text) + (TextOffset * 2);

            // 放不下就换到上一行；换行后仍从左边起，不用缩进 —— 缩进会让两行的色块错位。
            if (x + width > canvasWidth - RightMargin && x > left)
            {
                x = left;
                top -= RowHeight;
            }

            items.Add(new ChartLegendItem(
                index,
                text,
                percent,
                hidden?.Contains(index) == true,
                new ChartRect(x, top, width, RowHeight)));
            x += width;
        }

        return items;
    }

    /// <summary>整个图例占的高度；没有条目时为 0。</summary>
    /// <remarks>
    /// 用「最后一行的底 − 最上一行的顶」算，而不是「行数 × 14」：
    /// 换行是逐项发生的，只有真的排一遍才知道行数。
    /// </remarks>
    public static double BandHeight(IReadOnlyList<ChartLegendItem> items)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        var top = double.MaxValue;
        var bottom = double.MinValue;
        foreach (var item in items)
        {
            top = Math.Min(top, item.Rect.Y);
            bottom = Math.Max(bottom, item.Rect.Bottom);
        }

        return bottom - top;
    }

    /// <summary>图例文字：带百分比时「名字 12.3%」，名字过长按显示宽度截断。</summary>
    public static string Format(string name, double? percent) =>
        percent is { } value
            ? $"{ChartSvg.Truncate(name, NameCharsWithPercent)} {value.ToString("0.#", CultureInfo.InvariantCulture)}%"
            : ChartSvg.Truncate(name, NameChars);
}

/// <summary>
/// 一张图的交互状态：哪些系列被隐藏、纵轴放大到几倍、放大锚在哪个高度。
/// </summary>
/// <remarks>
/// 状态与 <see cref="ChartSpec"/> 分开的理由：数据是查询结果、要跨进程传，
/// 而「我刚点了图例把杭州藏起来」只是<b>这一次看</b>的事 —— 混进数据模型会让每次重跑都记着上一次的隐藏项。
/// <para>
/// 缩放只作用于纵轴（<see cref="Zoom"/> &gt; 1 时纵轴范围收窄到 1/zoom）：
/// 饼图、雷达、漏斗没有纵轴，它们忽略本状态，但图例隐藏对它们同样有效。
/// </para>
/// </remarks>
public sealed record ChartViewState
{
    /// <summary>原始状态：没有隐藏、不缩放。</summary>
    public static ChartViewState Default { get; } = new();

    /// <summary>被隐藏的条目下标（笛卡尔/雷达是系列下标，饼图/漏斗是分类下标）。</summary>
    public IReadOnlySet<int> HiddenSeries { get; init; } = new HashSet<int>();

    /// <summary>纵轴放大倍数（1 = 原样）。</summary>
    public double Zoom { get; init; } = 1;

    /// <summary>放大的锚点：0 表示绘图区底边、1 表示顶边。<c>0.5</c> 表示居中。</summary>
    public double Anchor { get; init; } = 0.5;

    /// <summary>是否还是初始状态（没有隐藏、没缩放）：绘制端据此决定要不要显示「复位」提示。</summary>
    public bool IsDefault => Zoom <= 1.0001 && HiddenSeries.Count == 0;
}

/// <summary>
/// 图表交互：把一次点击/滚轮翻译成新的 <see cref="ChartViewState"/>。
/// </summary>
/// <remarks>
/// 交互语义放内核、事件源放两端：Avalonia 自绘直接调这里，WPF 的 WebView 把点击坐标回传给宿主再调这里。
/// 于是「点图例隐藏系列」「滚轮放大到几倍」在两端是同一套判定 ——
/// 各写一遍必然出现「Arc 能点中、WebView 差 3px 点不中」。
/// </remarks>
public static class ChartInteraction
{
    /// <summary>最小缩放（= 原始视图）。</summary>
    public const double MinZoom = 1;

    /// <summary>最大缩放：再往上放，一个刻度就占满整屏，没有意义。</summary>
    public const double MaxZoom = 20;

    /// <summary>命中图例：返回被点中的那一项。</summary>
    public static ChartLegendItem? HitLegend(ChartLayout layout, double x, double y)
    {
        foreach (var item in layout.LegendItems)
        {
            if (x >= item.Rect.X && x <= item.Rect.Right && y >= item.Rect.Y && y <= item.Rect.Bottom)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>切换某一项的显示/隐藏。</summary>
    public static ChartViewState ToggleLegend(ChartViewState state, ChartLegendItem item) =>
        Toggle(state, item.SeriesIndex);

    /// <summary>按颜色号切换显示/隐藏（图例命中之外的入口，比如脚本或测试）。</summary>
    public static ChartViewState Toggle(ChartViewState state, int index)
    {
        // 复制一份再改：状态是 record、被上一层界面持有，直接改集合会让「上一帧」也跟着变。
        var hidden = new HashSet<int>(state.HiddenSeries);
        if (!hidden.Remove(index))
        {
            hidden.Add(index);
        }

        return state with { HiddenSeries = hidden };
    }

    /// <summary>
    /// 缩放：<paramref name="factor"/> &gt; 1 放大、&lt; 1 缩小，<paramref name="anchor"/> 是锚点高度（0–1）。
    /// </summary>
    /// <remarks>
    /// 锚点决定「放大时视线停在哪里」：滚轮在靠近顶部的数据点上，顶部就该留在原地。
    /// 缩回 1 时锚点一并复位成居中，否则下一次放大还会偏在上一处。
    /// </remarks>
    public static ChartViewState Zoom(ChartViewState state, double factor, double anchor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            return state;
        }

        var zoom = Math.Clamp(state.Zoom * factor, MinZoom, MaxZoom);
        return zoom <= MinZoom + 0.001
            ? state with { Zoom = MinZoom, Anchor = 0.5 }
            : state with { Zoom = zoom, Anchor = Math.Clamp(anchor, 0, 1) };
    }

    /// <summary>复位：清掉隐藏项、缩放回 1。</summary>
    public static ChartViewState Reset() => ChartViewState.Default;

    /// <summary>把画布上的 y 换算成缩放锚点（0 底、1 顶），超出绘图区时夹到端点。</summary>
    public static double AnchorAt(ChartLayout layout, double y) =>
        layout.Plot.Height <= 0
            ? 0.5
            : Math.Clamp((layout.Plot.Bottom - y) / layout.Plot.Height, 0, 1);

    /// <summary>滚轮增量 → 缩放倍率：每一格 15%，与浏览器/Excel 的手感接近。</summary>
    public static double FactorFor(double delta) => Math.Pow(1.15, delta);
}
