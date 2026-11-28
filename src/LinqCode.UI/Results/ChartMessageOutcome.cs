using LinqCode.Core.Charts;

namespace LinqCode.UI.Results;

/// <summary>
/// 一条图表交互消息处理完之后要做的三件事之一：写回状态、换掉那块 SVG、或者把下钻请求交给宿主。
/// </summary>
/// <remarks>
/// 【为什么三件事共用一个返回类型】它们本来就是同一条消息的三种出口，而且互斥：
/// 点图例/滚轮 → 换 SVG；双击 → 换 SVG；点数据点 → 交给宿主插文本（不动视图）。
/// 拆成「返回 bool + out 参数」的话，调用方仍然要按顺序判断，但编译器不再帮忙保证
/// <see cref="SvgMarkup"/> 与 <see cref="DrillDown"/> 不会同时有值。
/// </remarks>
/// <param name="Id">这张图在 <c>data-chart</c> 里的编号（回写脚本按它定位）。</param>
/// <param name="State">处理后的交互状态，已写回宿主的状态表。</param>
/// <param name="SvgMarkup">要替换进那一块 <c>div</c> 的 SVG；下钻时为 null（不改视图）。</param>
/// <param name="DrillDown">要插到编辑器的下钻请求；非下钻时为 null。</param>
internal sealed record ChartMessageOutcome(
    int Id,
    ChartViewState State,
    string? SvgMarkup,
    ChartDrillDownRequest? DrillDown);
