using System.Globalization;

namespace LinqCode.Core.Charts;

/// <summary>
/// 图表绘制程序：一门心思把 <see cref="ChartLayout"/> 画到 <see cref="IChartCanvas"/> 上。
/// </summary>
/// <remarks>
/// 这里是<b>唯一一份画法</b>：结果页的内联 SVG、Avalonia 的自绘控件、两端导出的 PNG 都调它，
/// 因此「网格线透明度 0.14」「面积填充 18%」「漏斗段内白字」这类细节只写一遍。
/// 布局仍在 <see cref="ChartGeometry"/>（两端共用），本类只管顺序与样式。
/// <para>
/// 顺序有要求，不是随手排的：面积填充必须先于折线（线压在填充上才看得清边界）、
/// 雷达环上的数值必须最后画并垫底色（数据多边形会从数字上穿过去）、
/// 图例必须最后画（它排在最底下，前面的图元不该压到它）。
/// </para>
/// </remarks>
public static class ChartPainter
{
    /// <summary>纵轴/横轴/图例的字号（px）。</summary>
    public const double AxisFontSize = 10.5;

    /// <summary>标题字号。</summary>
    private const double TitleFontSize = 12.5;

    /// <summary>坐标轴名与空状态的透明度。</summary>
    private const double MutedOpacity = 0.7;

    /// <summary>
    /// 画一张图。<paramref name="foreground"/> 是文字与网格线颜色，<paramref name="background"/> 是画布底色。
    /// </summary>
    /// <remarks>
    /// 空数据不抛异常，画一句提示 —— 导出空图比导出异常堆栈有用。
    /// <para>
    /// <paramref name="emptyHint"/> / <paramref name="radarHint"/> 留空时用内核默认文案（中文），
    /// 界面需要跟随界面语言时由调用方传入自己的资源串：文案属于本地化层，不能写死在绘图程序里。
    /// </para>
    /// </remarks>
    public static void Paint(
        IChartCanvas canvas,
        ChartSpec? spec,
        IReadOnlyList<string> palette,
        string foreground,
        string background,
        string? emptyHint = null,
        string? radarHint = null,
        ChartViewState? state = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(palette);

        var normalized = ChartSpec.Normalize(spec);
        var layout = ChartGeometry.Compute(normalized, canvas.Width, canvas.Height, state);

        // 底色先铺满：导出的 PNG 不能是透明的，否则贴到深色页面上只剩线条。
        canvas.FillRect(0, 0, layout.Canvas.Width, layout.Canvas.Height, background);

        if (!string.IsNullOrWhiteSpace(normalized.Title))
        {
            canvas.DrawText(
                normalized.Title!,
                layout.Canvas.Width / 2,
                20,
                TitleFontSize,
                foreground,
                anchor: ChartTextAnchor.Middle,
                bold: true);
        }

        if (normalized.IsEmpty)
        {
            canvas.DrawText(
                emptyHint ?? ChartSvg.EmptyHint,
                layout.Canvas.Width / 2,
                layout.Canvas.Height / 2,
                12,
                foreground,
                0.65,
                ChartTextAnchor.Middle);
            return;
        }

        switch (layout.Kind)
        {
            case ChartKind.Pie:
                PaintPie(canvas, layout, palette, foreground);
                break;
            case ChartKind.Radar:
                PaintRadar(canvas, layout, palette, foreground, background, radarHint);
                break;
            case ChartKind.Funnel:
                PaintFunnel(canvas, layout, palette, background);
                break;
            default:
                PaintCartesian(canvas, layout, normalized, palette, foreground, background);
                break;
        }

        // 图例最后画：它排在最底下，雷达数值块 / 漏斗段都可能压到同一片像素。
        PaintLegend(canvas, layout, palette, foreground);
    }

    // ------------------------------------------------------------------ 笛卡尔

    private static void PaintCartesian(
        IChartCanvas canvas,
        ChartLayout layout,
        ChartSpec spec,
        IReadOnlyList<string> palette,
        string foreground,
        string background)
    {
        var plot = layout.Plot;

        // 网格线 + 纵轴标签
        foreach (var tick in layout.YTicks)
        {
            canvas.DrawLine(plot.X, tick.Y, plot.Right, tick.Y, foreground, 0.14, 1);

            // 右对齐到绘图区左侧 8px：数字位数不同也不会左右晃。
            canvas.DrawText(tick.Label, plot.X - 8, tick.Y + 3.5, AxisFontSize, foreground, 0.75, ChartTextAnchor.End);
        }

        // 右轴刻度：只有双轴图才有。只画标签与一条淡轴线、不画网格线 ——
        // 两条轴共用同一段像素高度，两套网格交错会让人把网格当成数据。
        if (layout.HasSecondaryAxis)
        {
            canvas.DrawLine(plot.Right, plot.Y, plot.Right, plot.Bottom, foreground, 0.3, 1);
            foreach (var tick in layout.YTicksRight)
            {
                canvas.DrawText(
                    tick.Label,
                    plot.Right + 8,
                    tick.Y + 3.5,
                    AxisFontSize,
                    foreground,
                    0.75,
                    ChartTextAnchor.Start);
            }
        }

        // 零线画实一点：正负混合时没有零线几乎读不出方向。
        if (layout.MinValue < 0 && layout.MaxValue > 0)
        {
            var zeroY = plot.Bottom - (((0 - layout.MinValue) / (layout.MaxValue - layout.MinValue)) * plot.Height);
            canvas.DrawLine(plot.X, zeroY, plot.Right, zeroY, foreground, 0.45, 1);
        }

        // 横轴标签：按带宽估算能放几个字，太窄就只画省略号，绝不叠字。
        var bandWidth = layout.Bands.Count == 0 ? plot.Width : plot.Width / layout.Bands.Count;
        var maxChars = (int)Math.Floor(bandWidth / 7.0);
        foreach (var band in layout.Bands)
        {
            var label = maxChars <= 1 ? "…" : ChartSvg.Truncate(band.Label, Math.Min(maxChars, ChartSvg.MaxLabelChars));
            canvas.DrawText(label, band.Center, plot.Bottom + 14, AxisFontSize, foreground, 0.8, ChartTextAnchor.Middle);
        }

        // 柱状
        foreach (var bar in layout.Bars)
        {
            canvas.FillRect(
                bar.Rect.X,
                bar.Rect.Y,
                bar.Rect.Width,
                Math.Max(bar.Rect.Height, 0.5),
                ChartPalette.Pick(palette, bar.SeriesIndex),
                1,
                2,
                MarkerTooltip(bar.Marker));
        }

        // 面积：先铺填充再描线，线压在填充上才看得清。
        foreach (var area in layout.Areas)
        {
            if (area.Points.Count == 0)
            {
                continue;
            }

            canvas.FillArea(area.Points, area.BaselineY, ChartPalette.Pick(palette, area.SeriesIndex), 0.18);
        }

        // 折线/面积连线（散点没有线：布局里 Lines 就是空的）
        foreach (var line in layout.Lines)
        {
            if (line.Points.Count == 0)
            {
                continue;
            }

            canvas.StrokePolyline(line.Points, ChartPalette.Pick(palette, line.SeriesIndex), 2, 1, false, true);
        }

        // 点标记：折线/面积画空心圆，散点画实心圆（只看点位、没有连线可依）。
        // 每点带 tooltip，于是「悬浮看数值」在 WebView 里由浏览器原生提示承担，不需要注入脚本。
        if (layout.Kind != ChartKind.Bar)
        {
            var filled = layout.Kind == ChartKind.Scatter;
            foreach (var marker in layout.Markers)
            {
                var color = ChartPalette.Pick(palette, marker.SeriesIndex);
                canvas.DrawCircle(
                    marker.X,
                    marker.Y,
                    filled ? 3.6 : 2.6,
                    filled ? color : background,
                    color,
                    1.6,
                    MarkerTooltip(marker));
            }
        }

        // 轴名：横轴名居中贴底，纵轴名竖排贴左（旋转 -90 度后文字沿 y 轴向上）。
        if (!string.IsNullOrWhiteSpace(spec.XTitle))
        {
            canvas.DrawText(
                spec.XTitle!,
                plot.CenterX,
                layout.Canvas.Height - 2,
                AxisFontSize,
                foreground,
                MutedOpacity,
                ChartTextAnchor.Middle);
        }

        if (!string.IsNullOrWhiteSpace(spec.YTitle))
        {
            canvas.DrawText(
                spec.YTitle!,
                12,
                plot.CenterY,
                AxisFontSize,
                foreground,
                MutedOpacity,
                ChartTextAnchor.Middle,
                false,
                -90);
        }
    }

    // ------------------------------------------------------------------ 饼图

    private static void PaintPie(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string foreground)
    {
        var (cx, cy, radius) = ChartGeometry.PieCircle(layout);
        foreach (var slice in layout.Slices)
        {
            var color = ChartPalette.Pick(palette, slice.SeriesIndex);

            // 100% 时一整圈：任何绘制端的圆弧都得靠「起点终点重合」凑，必然画不出来，
            // 所以这里直接换成整圆，而不是交给设备各自处理边界。
            if (slice.SweepAngle >= 359.999)
            {
                canvas.FillCircle(cx, cy, radius, color);
                continue;
            }

            canvas.FillPie(
                cx,
                cy,
                radius,
                slice.StartAngle,
                slice.SweepAngle,
                color,
                foreground,
                0.25,
                1);
        }
    }

    // ------------------------------------------------------------------ 雷达图

    /// <summary>
    /// 雷达图：刻度环 + 轴 + 每个系列一条闭合折线。
    /// </summary>
    /// <remarks>
    /// 环用折线而不是圆：环的边数跟着轴数走，画成正圆会让读者以为轴之间是连续量。
    /// 轴数不足时只印一句提示，不画任何残图。
    /// </remarks>
    private static void PaintRadar(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string foreground,
        string background,
        string? hint)
    {
        if (layout.RadarAxes.Count < 3)
        {
            canvas.DrawText(
                hint ?? ChartSvg.RadarHint,
                layout.Canvas.Width / 2,
                layout.Canvas.Height / 2,
                12,
                foreground,
                0.65,
                ChartTextAnchor.Middle);
            return;
        }

        var cx = layout.Plot.CenterX;
        var cy = layout.Plot.CenterY;

        foreach (var ring in layout.RadarRings)
        {
            canvas.StrokePolyline(ring.Points, foreground, 1, 0.16, true);
        }

        foreach (var axis in layout.RadarAxes)
        {
            canvas.DrawLine(cx, cy, axis.TipX, axis.TipY, foreground, 0.16, 1);
        }

        foreach (var axis in layout.RadarAxes)
        {
            // 锚点由内核按角度给出：左右两侧分别向两侧排，正上/正下居中。
            canvas.DrawText(
                ChartSvg.Truncate(axis.Label, ChartSvg.MaxRadarLabelChars),
                axis.LabelX,
                axis.LabelY + 3.5,
                AxisFontSize,
                foreground,
                0.8,
                ParseAnchor(axis.Anchor));
        }

        foreach (var shape in layout.RadarShapes)
        {
            if (shape.Points.Count < 3)
            {
                continue;
            }

            var color = ChartPalette.Pick(palette, shape.SeriesIndex);
            canvas.FillPolygon(shape.Points, color, 0.14, color, 2, null, true);
        }

        // 顶点也画出来并带提示：雷达图的「读一个值」就是读某个轴上的顶点。
        foreach (var marker in layout.Markers)
        {
            canvas.DrawCircle(
                marker.X,
                marker.Y,
                2.6,
                background,
                ChartPalette.Pick(palette, marker.SeriesIndex),
                1.6,
                MarkerTooltip(marker));
        }

        // 环的值贴着第一根轴（正上方那根）右侧写：与 ECharts 同位置。
        // 放在最后画、并且垫一块底色 —— 先画的话，数据多边形会从数字上面穿过去。
        foreach (var ring in layout.RadarRings)
        {
            var width = (ring.Label.Length * 5.8) + 6;
            const double height = 12;
            var x = cx + 3;
            var centerY = cy - ring.Radius;
            canvas.FillRect(x, centerY - (height / 2), width, height, background, 1, 2);
            canvas.DrawText(ring.Label, x + 3, centerY + 3, 9.5, foreground, 0.6);
        }
    }

    // ------------------------------------------------------------------ 漏斗图

    /// <summary>漏斗图：每段一个梯形，段内写「阶段 + 数值」，悬停给出系列与占比。</summary>
    /// <remarks>
    /// 段内文字用固定白字：底色是系列色（两套主题都已保证是饱和色），
    /// 用前景色会出现深色主题下白字、浅色主题下深字压在彩色块上的两种观感，图例也就对不上。
    /// </remarks>
    private static void PaintFunnel(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string background)
    {
        foreach (var step in layout.FunnelSteps)
        {
            if (step.Points.Count < 4)
            {
                continue;
            }

            var color = ChartPalette.Pick(palette, step.Index);
            var marker = layout.Markers.FirstOrDefault(m => m.SeriesIndex == step.Index);
            canvas.FillPolygon(step.Points, color, 1, background, 1, MarkerTooltip(marker));

            // 文字宽度按梯形窄边算：宁可截断，也不要文字溢出到背景上。
            var topWidth = step.Points[1].X - step.Points[0].X;
            var bottomWidth = step.Points[2].X - step.Points[3].X;
            var chars = (int)Math.Floor(Math.Min(topWidth, bottomWidth) / 7.0);
            var value = FormatValue(step.Value);
            var body = chars < 4
                ? value
                : ChartSvg.Truncate(step.Label, Math.Min(chars - 2, ChartSvg.MaxLabelChars)) + "  " + value;
            var centerY = (step.Points[0].Y + step.Points[3].Y) / 2;

            canvas.DrawText(
                body,
                step.Points[0].X + (topWidth / 2),
                centerY + 3.5,
                AxisFontSize,
                "#FFFFFF",
                1,
                ChartTextAnchor.Middle,
                true);
        }
    }

    // ------------------------------------------------------------------ 图例

    /// <summary>图例：位置与文字全部来自布局，这里只负责落笔与灰化。</summary>
    /// <remarks>
    /// 排布（含换行、命中矩形）在 <see cref="ChartLegend.Arrange"/>，所以点图例的命中区与画出来的
    /// 色块是同一个矩形 —— 不会出现「看着在色块上，点下去没反应」。
    /// 隐藏项只降透明度、不移位：位置一变用户就找不到刚才点的那一项，也就点不回来了。
    /// </remarks>
    private static void PaintLegend(
        IChartCanvas canvas,
        ChartLayout layout,
        IReadOnlyList<string> palette,
        string foreground)
    {
        foreach (var item in layout.LegendItems)
        {
            canvas.FillRect(
                item.SwatchX,
                item.SwatchY,
                ChartLegend.SwatchSize,
                ChartLegend.SwatchSize,
                ChartPalette.Pick(palette, item.SeriesIndex),
                item.Hidden ? 0.3 : 1,
                2);

            canvas.DrawText(
                item.Text,
                item.TextX,
                item.BaselineY,
                AxisFontSize,
                foreground,
                item.Hidden ? 0.4 : 0.85);
        }
    }

    // ------------------------------------------------------------------ 工具

    /// <summary>悬浮提示文案：系列（双轴要标出）· 分类：数值。三个出口共用一套措辞。</summary>
    /// <remarks>公开给界面自绘：悬浮卡与 SVG 的 <c>&lt;title&gt;</c> 必须一字不差，否则同一张图两处读法不同。</remarks>
    public static string? MarkerTooltip(ChartMarker? marker)
    {
        if (marker is null)
        {
            return null;
        }

        var name = string.IsNullOrWhiteSpace(marker.SeriesName)
            ? string.Empty
            : marker.SeriesName + (marker.Secondary ? ChartSvg.SecondarySuffix : string.Empty) + " · ";
        var label = string.IsNullOrWhiteSpace(marker.Label) ? string.Empty : marker.Label + "：";
        return name + label + FormatValue(marker.Value);
    }

    /// <summary>提示里的数值：最多两位小数、不带千分位，与纵轴刻度同口径。</summary>
    /// <remarks>公开给下钻用（<see cref="ChartDrillDown.InsertText"/>）：往编辑器里插的数值必须与图上读到的一字不差。</remarks>
    public static string FormatValue(double value) =>
        double.IsFinite(value) ? value.ToString("0.##", CultureInfo.InvariantCulture) : "0";

    private static ChartTextAnchor ParseAnchor(string? anchor) => anchor switch
    {
        "middle" => ChartTextAnchor.Middle,
        "end" => ChartTextAnchor.End,
        _ => ChartTextAnchor.Start,
    };
}
