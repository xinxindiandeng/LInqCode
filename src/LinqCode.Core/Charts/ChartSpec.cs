using System.Text.Json.Serialization;

namespace LinqCode.Core.Charts;

/// <summary>图表类型。参考实现按 ECharts 分五类（笛卡尔/饼/漏斗/雷达/极坐标），这里覆盖最常用的七种图形。</summary>
/// <remarks>
/// 新增一种图只需要回答三个问题：<b>要不要画基线以上的填充</b>（<see cref="Area"/>）、
/// <b>要不要连线</b>（<see cref="Scatter"/> 不连）、<b>坐标是不是笛卡尔</b>
/// （<see cref="Pie"/>/<see cref="Radar"/>/<see cref="Funnel"/> 走各自的几何）。
/// 坐标仍由 <see cref="ChartGeometry"/> 统一算，两个前端因此不用各推一套公式。
/// </remarks>
public enum ChartKind
{
    /// <summary>折线：连续量随时间/序号变化。</summary>
    Line,

    /// <summary>柱状：分类量之间比大小。</summary>
    Bar,

    /// <summary>饼图：只看占比，取值集合里的第一个系列。</summary>
    Pie,

    /// <summary>面积图：折线 + 到零线的填充，用来读「累积量」而不只是「趋势」。</summary>
    Area,

    /// <summary>散点图：只画点不连线；点太密时连线会把无关的两点读成一段趋势。</summary>
    Scatter,

    /// <summary>雷达图：多维评分看「形状」而不是「趋势」；轴数少于 3 围不成多边形。</summary>
    Radar,

    /// <summary>漏斗图：逐级转化，每段按自身数值收窄，形状本身就是「流失率」。</summary>
    Funnel,
}

/// <summary>一个数据点：分类标签 + 数值。</summary>
/// <remarks>
/// 标签用字符串而不是 <c>object</c>：图表要在两个前端都画出来，
/// 跨进程还要走 JSON，提前定成字符串能省掉「谁来格式化日期」这类分叉。
/// </remarks>
public sealed record ChartPoint(string Label, double Value);

/// <summary>一条系列（图例里的一项）。</summary>
/// <remarks>
/// <see cref="Axis"/> 决定这条系列读左轴还是右轴：金额（万元）与毛利率（%）画在同一张图上时，
/// 共用一根轴会让毛利率变成贴着横轴的一条直线。轴号放在系列上而不是图上，
/// 是因为「哪条读右轴」本来就是逐系列的选择。
/// </remarks>
public sealed record ChartSeries(string Name, IReadOnlyList<ChartPoint> Points, int Axis = 0)
{
    /// <summary>是否画在次轴（右侧刻度）上。</summary>
    /// <remarks>
    /// 派生值不打进 JSON：结果块跨进程只需轴号，序列化一份派生布尔值等于每次多传一个可能不一致的字段。
    /// </remarks>
    [JsonIgnore]
    public bool OnSecondaryAxis => Axis == 1;
}

/// <summary>
/// 一张图的完整数据描述：类型、标题、系列、轴名。
/// </summary>
/// <remarks>
/// 这里只放「画什么」，不含任何尺寸与颜色 —— 那些属于绘制端。
/// 布局由 <see cref="ChartLayout"/> 从本描述算出，两个前端拿同一份布局各画一遍。
/// </remarks>
public sealed record ChartSpec(
    string? Title,
    ChartKind Kind,
    IReadOnlyList<ChartSeries> Series,
    string? XTitle = null,
    string? YTitle = null)
{
    /// <summary>空图（没有系列或全是空系列）：绘制端据此显示占位文案而不是空白坐标轴。</summary>
    /// <remarks>
    /// 计算属性不打进 JSON：结果块跨进程走 JSON-RPC，把派生值也序列化等于每次多传一份分类表，
    /// 而且反序列化时它没有 setter，纯属噪声。
    /// </remarks>
    [JsonIgnore]
    public bool IsEmpty => Series.Count == 0 || Series.All(s => s.Points.Count == 0);

    /// <summary>分类标签：按系列出现顺序取并集，保证两个前端画出来的横轴顺序一致。</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Categories
    {
        get
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>();
            foreach (var series in Series)
            {
                foreach (var point in series.Points)
                {
                    if (seen.Add(point.Label))
                    {
                        list.Add(point.Label);
                    }
                }
            }

            return list;
        }
    }

    /// <summary>
    /// 规范化：丢掉空系列、把 NaN/∞ 当 0、补上系列名与标题。
    /// </summary>
    /// <remarks>
    /// 数值清洗放在这里而不是绘制端，是因为两个前端各清一次必然清出两种结果；
    /// 而且 <c>double.NaN</c> 进坐标计算会把整条折线算成 NaN，画面直接消失。
    /// </remarks>
    public static ChartSpec Normalize(ChartSpec? spec)
    {
        if (spec is null)
        {
            return new ChartSpec(null, ChartKind.Line, []);
        }

        var series = new List<ChartSeries>(spec.Series.Count);
        for (var index = 0; index < spec.Series.Count; index++)
        {
            var item = spec.Series[index];
            if (item is null || item.Points.Count == 0)
            {
                continue;
            }

            var points = new ChartPoint[item.Points.Count];
            for (var i = 0; i < points.Length; i++)
            {
                var point = item.Points[i] ?? new ChartPoint(string.Empty, 0);
                var value = double.IsFinite(point.Value) ? point.Value : 0;
                points[i] = new ChartPoint(point.Label ?? string.Empty, value);
            }

            var name = string.IsNullOrWhiteSpace(item.Name) ? $"系列 {index + 1}" : item.Name;
            // 轴号原样带过：Normalize 是唯一的数据清洗入口，漏掉这一项会让双轴图静默退化成单轴。
            series.Add(new ChartSeries(name, points, item.Axis == 1 ? 1 : 0));
        }

        // 全部系列都在次轴等于没有主轴：左侧只剩一条无意义的 0…1 刻度，把第一条挪回左轴。
        if (series.Count > 0 && series.All(s => s.Axis == 1))
        {
            series[0] = series[0] with { Axis = 0 };
        }

        return spec with { Series = series };
    }
}
