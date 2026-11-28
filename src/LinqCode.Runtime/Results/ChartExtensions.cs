using LinqCode.Core.Charts;

namespace LinqCode.Runtime.Results;

/// <summary>
/// 脚本里可用的 <c>Chart()</c>。与参考实现一样是「取序列 → 输出一张图」的扩展方法，
/// 返回原序列，所以可以接着链式 <c>.Dump()</c>。
/// </summary>
/// <remarks>
/// 参考实现的 <c>Chart</c> 是一整套流式 API（<c>ChartBuilder</c> + ECharts 交互），
/// 这里先做最常用的一半：分类 + 数值 → 折线/柱状/饼图。
/// 坐标、刻度、图例全部由内核 <see cref="ChartGeometry"/> 算，前端只负责把线画出来，
/// 因此同一个脚本在 WPF 与 Avalonia 里长得一样。
/// </remarks>
public static class ChartExtensions
{
    /// <summary>
    /// 按分类与数值画图。<paramref name="x"/> 是分类（城市、月份、日期都行），<paramref name="y"/> 是数值。
    /// </summary>
    /// <example>
    /// <code>
    /// new[] { ("成都", 2180), ("杭州", 1280) }
    ///     .Chart(p => p.Item1, p => p.Item2, title: "城市金额", kind: ChartKind.Bar);
    /// </code>
    /// </example>
    public static IEnumerable<T> Chart<T>(
        this IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        string? title = null,
        ChartKind kind = ChartKind.Line)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);

        // 同一分类出现多次就累加：脚本里最常见的写法是「按城市汇总金额」，
        // 留两个同标签的点会让折线在原地折返，看起来像 bug。
        var acc = new PointAccumulator();
        foreach (var item in source)
        {
            acc.Add(Label(x(item)), y(item));
        }

        Write(title, kind, [new ChartSeries(title ?? "值", acc.ToPoints())]);
        return source;
    }

    /// <summary>按分类、数值、分组三函数画多系列图（分组值相同的数据归到一条系列里）。</summary>
    public static IEnumerable<T> Chart<T>(
        this IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        Func<T, object?> group,
        string? title = null,
        ChartKind kind = ChartKind.Line)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        ArgumentNullException.ThrowIfNull(group);

        // 按分组首次出现顺序建系列：顺序稳定，图例与配色才不会每次跑都不一样。
        var order = new List<string>();
        var buckets = new Dictionary<string, PointAccumulator>(StringComparer.Ordinal);
        foreach (var item in source)
        {
            var key = Label(group(item));
            if (!buckets.TryGetValue(key, out var acc))
            {
                acc = new PointAccumulator();
                buckets[key] = acc;
                order.Add(key);
            }

            acc.Add(Label(x(item)), y(item));
        }

        Write(title, kind, order.Select(key => new ChartSeries(key, buckets[key].ToPoints())).ToList());
        return source;
    }

    /// <summary>数值序列按序号作图：<c>Enumerable.Range(1, 30).Select(i =&gt; i * i).Chart("平方")</c>。</summary>
    public static IEnumerable<double> Chart(
        this IEnumerable<double> source,
        string? title = null,
        ChartKind kind = ChartKind.Line)
    {
        ArgumentNullException.ThrowIfNull(source);

        var index = 0;
        var points = new List<ChartPoint>();
        foreach (var value in source)
        {
            points.Add(new ChartPoint((++index).ToString(System.Globalization.CultureInfo.InvariantCulture), value));
        }

        Write(title, kind, [new ChartSeries(title ?? "值", points)]);
        return source;
    }

    /// <summary>
    /// 双轴图：左轴画 <paramref name="y"/>、右轴画 <paramref name="yRight"/>，两者量纲不同也画得清。
    /// </summary>
    /// <remarks>
    /// 单独一个方法名而不是再加重载：第三参是 <c>Func&lt;T, double&gt;</c> 时，返回 <c>int</c> 的分组 lambda
    /// （<c>Chart(x, y, p =&gt; p.Year)</c>）会同时匹配「分组」与「次轴」，重载解析按更具体的
    /// <c>double</c> 选中次轴版本 —— 一张本该分组的图会静默变成双轴图。
    /// </remarks>
    /// <example>
    /// <code>
    /// orders.ChartSecondary(
    ///     o => o.Month, o => o.Revenue, o => o.Margin,
    ///     rightName: "毛利率", leftName: "收入", title: "收入与毛利率");
    /// </code>
    /// </example>
    public static IEnumerable<T> ChartSecondary<T>(
        this IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        Func<T, double> yRight,
        string rightName,
        string? leftName = null,
        string? title = null,
        ChartKind kind = ChartKind.Line)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        ArgumentNullException.ThrowIfNull(yRight);

        // 两条系列各自按分类累加，但分类表取并集（ChartSpec.Categories 的职责）：
        // 两端数据点覆盖的分类不一致时，缺的那侧画成断开，而不是把两条线的点错位连起来。
        var left = new PointAccumulator();
        var right = new PointAccumulator();
        foreach (var item in source)
        {
            var label = Label(x(item));
            left.Add(label, y(item));
            right.Add(label, yRight(item));
        }

        Write(
            title,
            kind,
            [
                new ChartSeries(string.IsNullOrWhiteSpace(leftName) ? "值" : leftName, left.ToPoints(), 0),
                new ChartSeries(string.IsNullOrWhiteSpace(rightName) ? "次轴" : rightName, right.ToPoints(), 1),
            ]);
        return source;
    }

    private static void Write(string? title, ChartKind kind, IReadOnlyList<ChartSeries> series)
    {
        var spec = ChartSpec.Normalize(new ChartSpec(title, kind, series));

        // 没有查询在跑时（比如在普通 C# 程序里引用本程序集）不报错，只是没有地方可写 —— 与 Dump 同口径。
        ResultsWriter.Current?.WriteChart(spec, title);
    }

    /// <summary>分类标签统一转成字符串：<c>null</c> 写成空串，避免图上出现「null」这种噪声。</summary>
    private static string Label(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>按分类累加：保持首次出现顺序，重复标签合并成一个点。</summary>
    private sealed class PointAccumulator
    {
        private readonly List<string> _order = [];
        private readonly Dictionary<string, double> _values = new(StringComparer.Ordinal);

        public void Add(string label, double value)
        {
            if (_values.TryGetValue(label, out var existing))
            {
                _values[label] = existing + (double.IsFinite(value) ? value : 0);
                return;
            }

            _values[label] = double.IsFinite(value) ? value : 0;
            _order.Add(label);
        }

        public List<ChartPoint> ToPoints()
        {
            var points = new List<ChartPoint>(_order.Count);
            foreach (var label in _order)
            {
                points.Add(new ChartPoint(label, _values[label]));
            }

            return points;
        }
    }
}
