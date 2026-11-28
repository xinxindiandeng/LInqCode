namespace LinqCode.Core.Charts;

/// <summary>文字锚点。与 SVG 的 <c>text-anchor</c> 同名同义，绘制端自己换算成对齐方式。</summary>
public enum ChartTextAnchor
{
    /// <summary>以给定 x 为左边界。</summary>
    Start,

    /// <summary>以给定 x 为中心。</summary>
    Middle,

    /// <summary>以给定 x 为右边界。</summary>
    End,
}

/// <summary>
/// 绘图设备：图表绘制程序唯一允许碰到的「落笔」接口。
/// </summary>
/// <remarks>
/// 为什么要有这层：同一张图有三个出口 —— 结果页里的内联 SVG（WPF）、Avalonia 的自绘控件、
/// 以及两端导出的 PNG。三个出口各写一遍「先画网格、再画柱、再画点」，必然画出三张略有差别的图，
/// 而且改动只改一处时没人知道另外两处漏了。所以绘制顺序与数值全部收在
/// <see cref="ChartPainter"/>，设备只回答「一条线怎么落到像素/标记上」。
/// <para>
/// 坐标语义统一按 SVG：<see cref="DrawText"/> 的 <c>y</c> 是<b>基线</b>，角度顺时针为正、
/// 0 度指向 12 点。位图设备自己把基线换成文本框左上角，这样三个出口的数值不需要各减一次偏移。
/// </para>
/// <para>
/// <c>tooltip</c> 参数只在 SVG 端有意义（写成子元素 <c>&lt;title&gt;</c>，浏览器原生悬浮提示）；
/// 位图端忽略 —— PNG 是静态图，没有悬浮这回事，但界面里的矢量图仍然要能看数值。
/// </para>
/// </remarks>
public interface IChartCanvas
{
    /// <summary>画布宽度（px）。布局已按它算好，设备不再缩放。</summary>
    double Width { get; }

    /// <summary>画布高度（px）。</summary>
    double Height { get; }

    /// <summary>填充矩形。柱子、图例色块、雷达环数值的垫底块都用它。</summary>
    void FillRect(
        double x,
        double y,
        double width,
        double height,
        string color,
        double opacity = 1,
        double cornerRadius = 0,
        string? tooltip = null);

    /// <summary>填充整圆。饼图恰好 100% 时用：圆弧命令画不出起点终点重合的整圆。</summary>
    void FillCircle(double centerX, double centerY, double radius, string color, double opacity = 1);

    /// <summary>填充 + 描边的圆点：折线/散点/雷达的顶点标记。</summary>
    void DrawCircle(
        double centerX,
        double centerY,
        double radius,
        string fill,
        string stroke,
        double strokeWidth,
        string? tooltip = null);

    /// <summary>画一条直线。网格线、轴线、雷达轴、零线都用它。</summary>
    void DrawLine(
        double x1,
        double y1,
        double x2,
        double y2,
        string color,
        double opacity = 1,
        double strokeWidth = 1);

    /// <summary>折线（不填充）。<paramref name="close"/> 为 true 时首尾相连（雷达刻度环）。</summary>
    void StrokePolyline(
        IReadOnlyList<ChartPointPlot> points,
        string color,
        double strokeWidth,
        double opacity = 1,
        bool close = false,
        bool roundJoin = false);

    /// <summary>填充多边形（可带描边）：雷达系列、漏斗段。</summary>
    /// <remarks><paramref name="roundJoin"/> 为 true 时折角按圆角连：雷达多边形必须与折线同一观感。</remarks>
    void FillPolygon(
        IReadOnlyList<ChartPointPlot> points,
        string fill,
        double fillOpacity = 1,
        string? stroke = null,
        double strokeWidth = 0,
        string? tooltip = null,
        bool roundJoin = false);

    /// <summary>面积图：折线 + 闭合到底线的填充块。<paramref name="baselineY"/> 由内核夹进绘图区。</summary>
    void FillArea(IReadOnlyList<ChartPointPlot> points, double baselineY, string fill, double opacity);

    /// <summary>扇形。<paramref name="sweepAngle"/> 接近 360 时设备可退化成整圆。</summary>
    void FillPie(
        double centerX,
        double centerY,
        double radius,
        double startAngle,
        double sweepAngle,
        string fill,
        string stroke,
        double strokeOpacity,
        double strokeWidth);

    /// <summary>画一段文字。<paramref name="y"/> 是基线，<paramref name="rotateDegrees"/> 绕 (x, y) 顺时针旋转。</summary>
    void DrawText(
        string text,
        double x,
        double y,
        double fontSize,
        string color,
        double opacity = 1,
        ChartTextAnchor anchor = ChartTextAnchor.Start,
        bool bold = false,
        double rotateDegrees = 0);
}
