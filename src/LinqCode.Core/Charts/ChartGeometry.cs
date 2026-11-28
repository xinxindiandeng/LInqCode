using System.Globalization;

namespace LinqCode.Core.Charts;

/// <summary>把 <see cref="ChartSpec"/> 算成可直接绘制的坐标。</summary>
public static partial class ChartGeometry
{
    /// <summary>左侧留白：够放 5 位数的纵轴标签。</summary>
    public const double PaddingLeft = 62;

    /// <summary>右侧留白：柱子不会顶到边。</summary>
    public const double PaddingRight = 20;

    /// <summary>顶部留白：有标题时标题占这里。</summary>
    public const double PaddingTop = 34;

    /// <summary>底部留白：横轴标签 + 轴名。</summary>
    public const double PaddingBottom = 38;

    /// <summary>纵轴期望的分段数（实际段数由「好看的数字」{1,2,2.5,5}×10^n 决定）。</summary>
    private const int TickTarget = 5;

    /// <summary>饼图外半径相对可用区域的比例。</summary>
    private const double PieRadiusRatio = 0.42;

    /// <summary>雷达图的刻度环数（25 / 50 / 75 / 100%）。</summary>
    private const int RadarRingCount = 4;

    /// <summary>雷达图轴标签离轴尖端的距离。</summary>
    private const double RadarLabelGap = 16;

    /// <summary>漏斗图最宽处占绘图区宽度的比例：再宽两边的段标签就放不下了。</summary>
    private const double FunnelWidthRatio = 0.78;

    /// <summary>漏斗段之间的缝隙：没有缝隙时相邻两段同色会糊成一块。</summary>
    private const double FunnelGap = 2;

    /// <summary>漏斗最后一段的收窄比例：收成尖角就读不出「还剩多少」。</summary>
    private const double FunnelTailRatio = 0.35;

    /// <summary>漏斗段的最小宽度：数值差三个数量级时，小段也不至于退成一条线。</summary>
    private const double FunnelMinWidth = 8;

    /// <summary>单根柱子的最大宽度：分类太少时防止柱子糊成整块色块。</summary>
    public const double MaxBarWidth = 96;

    /// <summary>
    /// 计算布局。<paramref name="width"/>/<paramref name="height"/> 小于最小尺寸时按最小值算，
    /// 免得窗口极窄时算出负的绘图区宽高（负宽会让某些绘制 API 直接抛）。
    /// </summary>
    public static ChartLayout Compute(
        ChartSpec? spec,
        double width,
        double height,
        ChartViewState? state = null)
    {
        state ??= ChartViewState.Default;
        var normalized = ChartSpec.Normalize(spec);
        var canvas = new ChartRect(0, 0, Math.Max(width, 120), Math.Max(height, 90));

        // 图例占的带子多高，取决于「排出来几行」；行数取决于条目文字里有没有百分比，而百分比来自布局本身。
        // 所以先按「不扣图例」算一遍拿百分比 → 排图例 → 再用扣掉图例的绘图区重算。
        // 两趟都是纯数学（没有 IO、没有大数组），代价可以忽略；换来的是图例永远压不到图元上
        // （漏斗图最明显：段是从上往下铺满的，原来图例正好盖住最后一段）。
        var draft = ComputeCore(normalized, canvas, state, legendBand: 0);
        var legend = normalized.IsEmpty
            ? []
            : ChartLegend.Arrange(
                BuildLegendEntries(normalized, draft),
                canvas.Width,
                draft.Plot.X,
                canvas.Bottom - 6,
                state.HiddenSeries);

        var layout = ComputeCore(normalized, canvas, state, ChartLegend.BandHeight(legend));
        return layout with { LegendItems = legend };
    }

    /// <summary>按「图例让出多少高度」算一次完整布局。</summary>
    private static ChartLayout ComputeCore(
        ChartSpec spec, ChartRect canvas, ChartViewState state, double legendBand)
    {
        // 双轴时右侧也要放刻度标签：留白取与左侧同宽，否则最右那一位数字会被画布裁掉。
        // 只在笛卡尔图里成立 —— 饼/雷达/漏斗不读纵轴，右侧留白只是浪费。
        var cartesian = spec.Kind is ChartKind.Line or ChartKind.Bar or ChartKind.Area or ChartKind.Scatter;
        var rightPadding = cartesian && spec.Series.Any(series => series.Axis == 1)
            ? PaddingLeft
            : PaddingRight;
        var plot = new ChartRect(
            PaddingLeft,
            PaddingTop,
            Math.Max(canvas.Width - PaddingLeft - rightPadding, 24),
            Math.Max(canvas.Height - PaddingTop - PaddingBottom - legendBand, 24));

        if (spec.IsEmpty)
        {
            return new ChartLayout(canvas, plot, [], [], [], [], [], [], [], 0, 0, spec.Kind);
        }

        // 饼/雷达/漏斗都不读纵轴：整块画布居中留 16 边距即可，否则圆心会被左侧刻度区顶偏。
        // 有标题时顶部让到 34（与笛卡尔同口径）：标题画在画布顶部，图形从 16 起步会压在标题上
        // —— 雷达图的第一根轴、漏斗图的第一段都正好长在那个位置。
        var radialTop = string.IsNullOrWhiteSpace(spec.Title) ? 16 : 34;
        var radial = new ChartRect(
            16,
            radialTop,
            Math.Max(canvas.Width - 32, 24),
            Math.Max(canvas.Height - radialTop - 16 - legendBand, 24));
        return spec.Kind switch
        {
            ChartKind.Line or ChartKind.Bar or ChartKind.Area or ChartKind.Scatter =>
                ComputeCartesian(spec, canvas, plot, state),
            ChartKind.Pie => ComputePie(spec, canvas, radial, state),
            ChartKind.Radar => ComputeRadar(spec, canvas, radial, state),
            _ => ComputeFunnel(spec, canvas, radial, state),
        };
    }

    /// <summary>
    /// 图例条目：饼图与漏斗是「每个分类一项」，其余是「每个系列一项」。
    /// </summary>
    /// <remarks>
    /// 条目必须取自 <see cref="ChartSpec"/> 而不是已过滤的布局 —— 否则被隐藏的那一项会从图例里消失，
    /// 用户也就再也点不回来（只剩一个再也不会出现的色块）。
    /// 百分比则来自布局（<paramref name="draft"/>），因为占比要按可见部分重算。
    /// </remarks>
    private static IReadOnlyList<(string Text, int Index, double? Percent)> BuildLegendEntries(
        ChartSpec spec, ChartLayout draft)
    {
        var entries = new List<(string Text, int Index, double? Percent)>(spec.Series.Count);
        switch (spec.Kind)
        {
            case ChartKind.Pie:
            {
                var series = spec.Series[0];
                for (var i = 0; i < series.Points.Count; i++)
                {
                    var percent = draft.Slices.FirstOrDefault(slice => slice.SeriesIndex == i)?.Percent;
                    entries.Add((series.Points[i].Label, i, percent));
                }

                break;
            }

            case ChartKind.Funnel:
            {
                // 与 ComputeFunnel 同一套顺序（按值降序）：图例顺序与段顺序不一致时，
                // 点第二项却隐藏了第三段，用户会以为点错了。
                var ordered = spec.Series[0].Points
                    .Select(point => (point.Label, Value: Math.Max(point.Value, 0)))
                    .OrderByDescending(item => item.Value)
                    .ToList();
                for (var i = 0; i < ordered.Count; i++)
                {
                    var percent = draft.FunnelSteps.FirstOrDefault(step => step.Index == i)?.Percent;
                    entries.Add((ordered[i].Label, i, percent));
                }

                break;
            }

            default:
            {
                for (var i = 0; i < spec.Series.Count; i++)
                {
                    var series = spec.Series[i];
                    // 次轴系列带后缀：图例里两个名字并列，不标「右轴」会以为读同一根刻度。
                    entries.Add((
                        series.Axis == 1 ? series.Name + ChartSvg.SecondarySuffix : series.Name,
                        i,
                        null));
                }

                break;
            }
        }

        return entries;
    }
}
