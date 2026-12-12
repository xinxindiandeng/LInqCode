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
    /// <summary>
    /// 传给脚本的命令行参数（<c>lprun script.linq a b</c> 里的 <c>a b</c>）。
    /// </summary>
    /// <remarks>
    /// 参考实现里脚本靠它读参数，而 <c>Environment.GetCommandLineArgs()</c> 拿到的是宿主进程的
    /// 完整命令行（含 <c>lprun.exe</c> 自己的开关），两者不能互相替代。
    /// <para>
    /// 没有参数时返回空数组而不是 <see langword="null"/>：脚本里的 <c>args[0]</c> 或
    /// <c>args.Length</c> 是常规写法，null 只会把「没给参数」变成一次 NRE。
    /// </para>
    /// </remarks>
    public static string[] CommandLineArgs => LinqCode.Runtime.Script.ScriptArguments.Current;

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
