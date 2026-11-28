using System.Globalization;

namespace LinqCode.Core.Charts;

/// <summary>矩形（左上角 + 宽高）。绘制端直接拿去画，不再做二次坐标换算。</summary>
public readonly record struct ChartRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CenterX => X + (Width / 2);

    public double CenterY => Y + (Height / 2);
}

/// <summary>纵轴刻度：数值、显示文本、画在画布上的 Y 坐标。</summary>
public sealed record ChartTick(double Value, string Label, double Y);

/// <summary>横轴上的一个分类带。</summary>
/// <remarks>
/// 同时给出 <see cref="Center"/> 与 <see cref="Left"/>/<see cref="Right"/>：
/// 折线要中心、柱状要带宽，两套前端都不用自己再推一遍。
/// </remarks>
public sealed record ChartBand(string Label, double Center, double Left, double Right);

/// <summary>折线的一个顶点。</summary>
public readonly record struct ChartPointPlot(double X, double Y);

/// <summary>一条折线/一个系列的点序列。</summary>
public sealed record ChartLine(int SeriesIndex, string Name, IReadOnlyList<ChartPointPlot> Points);

/// <summary>一根柱子。</summary>
public sealed record ChartBar(int SeriesIndex, ChartRect Rect)
{
    /// <summary>柱顶中心对应的数据点，供悬浮提示与命中测试共用。</summary>
    /// <remarks>挂在柱子上而不是让绘制端再按坐标反查：柱子是矩形、点是圆心，反查必然要写一套容差规则。</remarks>
    public ChartMarker? Marker { get; init; }
}

/// <summary>一块扇形。<see cref="StartAngle"/>/<see cref="SweepAngle"/> 用度，0 度为 12 点方向、顺时针为正。</summary>
public sealed record ChartSlice(int SeriesIndex, string Label, double Value, double StartAngle, double SweepAngle)
{
    /// <summary>占比（0–100），用于图例上的百分比标签。</summary>
    public double Percent { get; init; }
}

/// <summary>
/// 面积图上的一块填充：顶点已按分类顺序连好，<see cref="BaselineY"/> 是要闭合到的零线。
/// </summary>
/// <remarks>
/// 基线由核核算而不是让绘制端「取绘图区底边」：数值全为负时零线在绘图区上方，
/// 两块前端各判一次必然有一端填反（面积画到图外面去）。
/// </remarks>
public sealed record ChartArea(int SeriesIndex, IReadOnlyList<ChartPointPlot> Points, double BaselineY);

/// <summary>
/// 一个可命中的数据点：绘图坐标 + 原始数值。
/// </summary>
/// <remarks>
/// 存在的理由是<b>悬浮提示与命中测试要同一份数据</b>：绘制端按它画点，命中测试按它找最近点，
/// 两边若各自遍历 <see cref="ChartLine"/> 与 <see cref="ChartBar"/>，柱状图就没有提示、散点图找不到点。
/// 柱子也有 marker（落在柱顶中心），所以「悬浮在柱子上看数值」对五种图形都成立。
/// </remarks>
public sealed record ChartMarker(
    int SeriesIndex,
    string SeriesName,
    string Label,
    double Value,
    double X,
    double Y)
{
    /// <summary>这个点读的是次轴：提示文案要标出来，否则「32.4」是 32.4 万元还是 32.4% 读不出来。</summary>
    public bool Secondary { get; init; }
}

/// <summary>雷达图的一根轴：轴名、角度、尖端坐标、标签锚点。</summary>
/// <remarks>
/// 锚点（<see cref="Anchor"/>，取值 <c>middle</c>/<c>start</c>/<c>end</c>）也由内核给：
/// 左右两侧的轴标签要分别向右、向左排，两端各判一次余弦符号，必然有一端贴到多边形上去。
/// </remarks>
public sealed record ChartRadarAxis(
    string Label,
    double Angle,
    double TipX,
    double TipY,
    double LabelX,
    double LabelY,
    string Anchor);

/// <summary>雷达图的一圈刻度：数值、显示文本、半径、这一圈的多边形顶点。</summary>
/// <remarks>
/// 顶点也在内核算：环的边数跟着轴数走，两端各用一次 <c>sin/cos</c> 就多两处会算错的地方。
/// </remarks>
public sealed record ChartRadarRing(
    double Value,
    string Label,
    double Radius,
    IReadOnlyList<ChartPointPlot> Points);

/// <summary>雷达图的一个系列：顶点按轴顺序排好并首尾闭合，绘制端直接连线即可。</summary>
public sealed record ChartRadarShape(int SeriesIndex, string Name, IReadOnlyList<ChartPointPlot> Points);

/// <summary>
/// 漏斗图的一段：上宽下窄的梯形，<see cref="Points"/> 是四个角（左上、右上、右下、左下）。
/// </summary>
/// <remarks>
/// 给四个角而不是「上宽/下宽/纵向区间」三组数：绘制端拼路径时少一层换算，
/// 两端也就不会各算出一个偏移量把梯形画歪。
/// </remarks>
public sealed record ChartFunnelStep(
    int Index,
    string Label,
    double Value,
    IReadOnlyList<ChartPointPlot> Points,
    double Percent);

/// <summary>
/// 一张图的几何布局：画布、绘图区、刻度、分类带、折线点、柱子、扇形、面积块、可命中点。
/// </summary>
/// <remarks>
/// 布局下沉到内核的理由和语法关系图一样：两个前端各算一遍必然算出两种间距，
/// 「同一个脚本在 WPF 与 Avalonia 里长得不一样」是最难查的一类问题。
/// 这里只用 <see cref="double"/> 与字符串，不引用任何 UI 类型，因此可以单测。
/// </remarks>
public sealed record ChartLayout(
    ChartRect Canvas,
    ChartRect Plot,
    IReadOnlyList<ChartTick> YTicks,
    IReadOnlyList<ChartBand> Bands,
    IReadOnlyList<ChartLine> Lines,
    IReadOnlyList<ChartBar> Bars,
    IReadOnlyList<ChartSlice> Slices,
    IReadOnlyList<ChartArea> Areas,
    IReadOnlyList<ChartMarker> Markers,
    double MinValue,
    double MaxValue,
    ChartKind Kind)
{
    // 雷达/漏斗的几何用 init 属性而不是继续往构造参数里加：
    // 这两组只对一种图形有意义，其余六种全传空数组，位置参数加到十六个就没人能看对了。

    /// <summary>雷达图的轴（含轴名与标签锚点）。<see cref="ChartKind.Radar"/> 之外恒为空。</summary>
    public IReadOnlyList<ChartRadarAxis> RadarAxes { get; init; } = [];

    /// <summary>雷达图的刻度环。</summary>
    public IReadOnlyList<ChartRadarRing> RadarRings { get; init; } = [];

    /// <summary>雷达图的系列多边形。</summary>
    public IReadOnlyList<ChartRadarShape> RadarShapes { get; init; } = [];

    /// <summary>漏斗图的各段。</summary>
    public IReadOnlyList<ChartFunnelStep> FunnelSteps { get; init; } = [];

    /// <summary>次轴（右侧）刻度：只有存在 <see cref="ChartSeries.OnSecondaryAxis"/> 系列时才非空。</summary>
    /// <remarks>
    /// 次轴的刻度与主轴完全独立：两条轴共用同一段像素高度，各自的 min/max 不同，
    /// 所以刻度线只画标签不画网格线 —— 两套网格交错会让人把网格当成数据。
    /// </remarks>
    public IReadOnlyList<ChartTick> YTicksRight { get; init; } = [];

    /// <summary>次轴范围下限（无次轴时为 0）。</summary>
    public double RightMinValue { get; init; }

    /// <summary>次轴范围上限（无次轴时为 0）。</summary>
    public double RightMaxValue { get; init; }

    /// <summary>是否有系列读次轴：绘制端据此决定要不要画右侧刻度。</summary>
    public bool HasSecondaryAxis => YTicksRight.Count > 0;

    /// <summary>
    /// 图例条目：文字、颜色号、<b>命中矩形</b>都已排好。
    /// </summary>
    /// <remarks>
    /// 位置放在核算是为了让三件事天然一致：图例永远不会压到图元（它占的带子已经从绘图区扣掉了）、
    /// 点击命中区就是画出来的那块像素、两端换行位置相同。
    /// </remarks>
    public IReadOnlyList<ChartLegendItem> LegendItems { get; init; } = [];
}
