using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

/// <summary>
/// 脚本里的 <c>Util</c> 门面：参考实现把常用脚本 API 挂在 <c>Util</c> 上，
/// 脚本从 <c>Util.Chart(...)</c> 切过来时不用改调用形态。
/// </summary>
/// <remarks>
/// 只做转发，图表逻辑仍在 <see cref="ChartExtensions"/> —— 两套入口落到同一条写入路径，
/// 不会出现「扩展方法修好了、门面还是旧行为」的分叉。
/// </remarks>
public static partial class Util
{
    // 图表接线：把序列接到 Dump 的图表通道上（主轴/副轴）。
    /// <inheritdoc cref="ChartExtensions.Chart{T}(IEnumerable{T}, Func{T, object?}, Func{T, double}, string?, ChartKind)"/>
    public static IEnumerable<T> Chart<T>(
        IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.Chart(source, x, y, title, kind);

    /// <inheritdoc cref="ChartExtensions.Chart{T}(IEnumerable{T}, Func{T, object?}, Func{T, double}, Func{T, object?}, string?, ChartKind)"/>
    public static IEnumerable<T> Chart<T>(
        IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        Func<T, object?> group,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.Chart(source, x, y, group, title, kind);

    /// <inheritdoc cref="ChartExtensions.Chart(IEnumerable{double}, string?, ChartKind)"/>
    public static IEnumerable<double> Chart(
        IEnumerable<double> source,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.Chart(source, title, kind);

    /// <inheritdoc cref="ChartExtensions.ChartSecondary{T}(IEnumerable{T}, Func{T, object?}, Func{T, double}, Func{T, double}, string, string?, string?, ChartKind)"/>
    public static IEnumerable<T> ChartSecondary<T>(
        IEnumerable<T> source,
        Func<T, object?> x,
        Func<T, double> y,
        Func<T, double> yRight,
        string rightName,
        string? leftName = null,
        string? title = null,
        ChartKind kind = ChartKind.Line) =>
        ChartExtensions.ChartSecondary(source, x, y, yRight, rightName, leftName, title, kind);
}
