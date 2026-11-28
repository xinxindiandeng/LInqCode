using System.Globalization;

namespace LinqCode.Core.Charts;

public static partial class ChartGeometry
{
    // ------------------------------------------------------------------ 笛卡尔（折线 / 柱状）

    private static ChartLayout ComputeCartesian(
        ChartSpec spec, ChartRect canvas, ChartRect plot, ChartViewState state)
    {
        var categories = spec.Categories;
        var hidden = state.HiddenSeries;

        // 范围只统计可见系列：隐藏一条大值系列后纵轴跟着收窄，才看得出剩下的曲线在动
        // （否则「隐藏」只是把线抽掉、刻度还留在原来的量级上）。
        var (min, max) = ApplyZoom(Range(spec, axis: 0, hidden), state);
        // 次轴只有在「还有可见的次轴系列」时才存在：把唯一的次轴系列藏起来后，
        // 右侧那套刻度必须一起消失，否则图上会挂着一根没有任何线在读的轴。
        var hasSecondary = false;
        for (var i = 0; i < spec.Series.Count; i++)
        {
            if (spec.Series[i].Axis == 1 && !hidden.Contains(i))
            {
                hasSecondary = true;
                break;
            }
        }

        var (rightMin, rightMax) = hasSecondary ? ApplyZoom(Range(spec, axis: 1, hidden), state) : (0, 1);
        var ticks = BuildTicks(min, max, plot);
        // 次轴刻度与主轴共用同一段像素高度，只取各自的 min/max：这正是双轴的意义。
        var rightTicks = hasSecondary ? BuildTicks(rightMin, rightMax, plot) : [];
        var bands = BuildBands(categories, plot);

        // 标签 → 分类下标：多系列里各系列的点可能只覆盖部分分类，按标签对齐而不是按下标对齐。
        var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < categories.Count; i++)
        {
            indexOf[categories[i]] = i;
        }

        var lines = new List<ChartLine>(spec.Series.Count);
        var bars = new List<ChartBar>(spec.Series.Count * Math.Max(categories.Count, 1));
        var areas = new List<ChartArea>(spec.Series.Count);
        var markers = new List<ChartMarker>(spec.Series.Count * Math.Max(categories.Count, 1));
        var seriesCount = 0;
        for (var i = 0; i < spec.Series.Count; i++)
        {
            if (!hidden.Contains(i))
            {
                seriesCount++;
            }
        }

        // 槽位用「可见序号」而不是原下标：隐藏中间一条后不能留一个空档，
        // 否则剩下的柱子还是一样窄，看起来像「有一根没画出来」。
        var slotIndex = 0;
        for (var s = 0; s < spec.Series.Count; s++)
        {
            if (hidden.Contains(s))
            {
                continue;
            }

            // 槽位在这里取：柱状分支有自己的 continue，写在循环末尾会漏掉它。
            var slot = slotIndex++;
            var series = spec.Series[s];
            var secondary = series.Axis == 1;
            var (seriesMin, seriesMax) = secondary ? (rightMin, rightMax) : (min, max);

            // 零线：面积图要闭合到这里。数值全为负时零线在绘图区上方，必须夹进绘图区，
            // 否则填充会伸到标题或横轴外面去。按系列自己的轴算 —— 次轴全为正时零线在绘图区底边。
            var baseline = Math.Clamp(ValueToY(0, seriesMin, seriesMax, plot), plot.Y, plot.Bottom);

            if (spec.Kind == ChartKind.Bar)
            {
                foreach (var point in series.Points)
                {
                    if (!indexOf.TryGetValue(point.Label, out var index) || index >= bands.Count)
                    {
                        continue;
                    }

                    var rect = BarRect(bands[index], slot, seriesCount, point.Value, seriesMin, seriesMax, plot);
                    // 柱子也给 marker（落在柱顶中心）：悬浮提示对柱状图同样要生效。
                    var marker = new ChartMarker(s, series.Name, point.Label, point.Value, rect.CenterX, rect.Y)
                    {
                        Secondary = secondary,
                    };
                    markers.Add(marker);
                    bars.Add(new ChartBar(s, rect) { Marker = marker });
                }

                continue;
            }

            // 折线/面积/散点按分类顺序逐点连：缺的分类直接断开，不插值——插值会把「没数据」画成「有数据」。
            var points = new List<ChartPointPlot>(series.Points.Count);
            foreach (var point in series.Points)
            {
                if (!indexOf.TryGetValue(point.Label, out var index) || index >= bands.Count)
                {
                    continue;
                }

                // 放大后超出的点夹到绘图区边界：不夹会画到标题/图例上，比「贴着边」更像出错。
                var plotPoint = new ChartPointPlot(
                    bands[index].Center, ValueToYClamped(point.Value, seriesMin, seriesMax, plot));
                points.Add(plotPoint);
                markers.Add(new ChartMarker(s, series.Name, point.Label, point.Value, plotPoint.X, plotPoint.Y)
                {
                    Secondary = secondary,
                });
            }

            if (spec.Kind == ChartKind.Scatter)
            {
                // 散点不连线：连起来会把「两个点各测一次」读成「中间连续变化」。
                continue;
            }

            lines.Add(new ChartLine(s, series.Name, points));
            if (spec.Kind == ChartKind.Area && points.Count > 0)
            {
                areas.Add(new ChartArea(s, points, baseline));
            }
        }

        return new ChartLayout(canvas, plot, ticks, bands, lines, bars, [], areas, markers, min, max, spec.Kind)
        {
            YTicksRight = rightTicks,
            RightMinValue = hasSecondary ? rightMin : 0,
            RightMaxValue = hasSecondary ? rightMax : 0,
        };
    }

    /// <summary>一根柱子的矩形：同一分类带内按系列均分，留 20% 带内边距。</summary>
    /// <remarks>
    /// 柱子有最大宽度：分类很少时（比如三个城市一张图）如果不限宽，
    /// 柱子会变成三大块色块，看不出「这是一根柱子」。
    /// </remarks>
    private static ChartRect BarRect(
        ChartBand band, int seriesIndex, int seriesCount, double value, double min, double max, ChartRect plot)
    {
        var bandWidth = Math.Max(band.Right - band.Left, 1);
        var inner = bandWidth * 0.8;
        var slot = inner / Math.Max(seriesCount, 1);
        var gap = slot >= 6 ? 2 : 0;
        var barWidth = Math.Max(Math.Min(slot - gap, MaxBarWidth), 1);
        // 限宽后要回到槽位中间，否则柱子会贴着分类带左侧。
        var x = band.Left + (bandWidth * 0.1) + (slot * seriesIndex) + Math.Max((slot - gap - barWidth) / 2, 0);
        // 放大后柱顶会超出绘图区：夹到边界，否则柱子会盖住标题或压到横轴标签上。
        var y = ValueToYClamped(value, min, max, plot);
        var baseline = ValueToYClamped(0, min, max, plot);
        return new ChartRect(x, Math.Min(y, baseline), barWidth, Math.Abs(baseline - y));
    }

    /// <summary>分类带：等分绘图区宽度，中心点给折线用。</summary>
    private static List<ChartBand> BuildBands(IReadOnlyList<string> categories, ChartRect plot)
    {
        var bands = new List<ChartBand>(categories.Count);
        if (categories.Count == 0)
        {
            return bands;
        }

        var width = plot.Width / categories.Count;
        for (var i = 0; i < categories.Count; i++)
        {
            var left = plot.X + (width * i);
            bands.Add(new ChartBand(categories[i], left + (width / 2), left, left + width));
        }

        return bands;
    }
}
