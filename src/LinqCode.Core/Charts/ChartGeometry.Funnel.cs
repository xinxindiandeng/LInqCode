using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartGeometry
{
    // ------------------------------------------------------------------ 漏斗图

    /// <summary>
    /// 漏斗图：只取第一个系列，按数值降序逐级收窄。
    /// </summary>
    /// <remarks>
    /// 排序放在核核算：漏斗的语义是「逐级流失」，按输入顺序画时只要有一条回升的数据，
    /// 形状就会先收后放，读者第一反应是「哪里算错了」。同值走稳定排序，保持原顺序。
    /// 段高一律均分 —— 高度也跟着数值缩放等于用两个尺度讲同一件事，读数会互相误导。
    /// </remarks>
    private static ChartLayout ComputeFunnel(
        ChartSpec spec, ChartRect canvas, ChartRect plot, ChartViewState state)
    {
        var series = spec.Series[0];
        var hidden = state.HiddenSeries;
        var ordered = series.Points
            .Select(point => (point.Label, Value: Math.Max(point.Value, 0)))
            .OrderByDescending(item => item.Value)
            .ToList();

        // 段号保留「降序后的原始位置」、不重新编号：图例第 i 项就是这里第 i 段，
        // 藏掉中间一段之后其余段的颜色不会整体前移（同一个阶段换个颜色，读者会以为是另一条数据）。
        var visible = new List<int>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            if (!hidden.Contains(i))
            {
                visible.Add(i);
            }
        }

        var max = ordered.Count == 0 ? 0 : ordered.Max(item => item.Value);
        var sum = 0d;
        foreach (var index in visible)
        {
            sum += ordered[index].Value;
        }

        if (visible.Count == 0 || max <= 0 || sum <= 0)
        {
            return new ChartLayout(canvas, plot, [], [], [], [], [], [], [], 0, Math.Max(max, 0), ChartKind.Funnel);
        }

        var count = visible.Count;
        var stepHeight = Math.Max((plot.Height - (FunnelGap * (count - 1))) / count, 6);
        var maxWidth = Math.Max(plot.Width * FunnelWidthRatio, 24);
        var cx = plot.CenterX;

        var steps = new List<ChartFunnelStep>(count);
        var markers = new List<ChartMarker>(count);
        for (var slot = 0; slot < count; slot++)
        {
            var i = visible[slot];
            var topWidth = Math.Max(maxWidth * (ordered[i].Value / max), FunnelMinWidth);
            // 下一段的上宽就是本段的下宽：单看任何一段都是一个「继承了下一级流量」的梯形。
            // 下一段取「下一个可见段」而不是 i+1：中间那段被藏起来时，本段要直接接到它后面那个。
            var bottomWidth = slot + 1 < count
                ? Math.Max(maxWidth * (ordered[visible[slot + 1]].Value / max), FunnelMinWidth)
                : Math.Max(topWidth * FunnelTailRatio, FunnelMinWidth);

            var top = plot.Y + (slot * (stepHeight + FunnelGap));
            var bottom = top + stepHeight;
            var points = new List<ChartPointPlot>(4)
            {
                new(cx - (topWidth / 2), top),
                new(cx + (topWidth / 2), top),
                new(cx + (bottomWidth / 2), bottom),
                new(cx - (bottomWidth / 2), bottom),
            };

            var value = ordered[i].Value;
            steps.Add(new ChartFunnelStep(i, ordered[i].Label, value, points, value / sum * 100));
            markers.Add(new ChartMarker(i, series.Name, ordered[i].Label, value, cx, (top + bottom) / 2));
        }

        return new ChartLayout(canvas, plot, [], [], [], [], [], [], markers, 0, max, ChartKind.Funnel)
        {
            FunnelSteps = steps,
        };
    }
}
