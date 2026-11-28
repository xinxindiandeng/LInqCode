using LinqCode.Core.Charts;

namespace LinqCode.UI.Results;

/// <summary>
/// 图表下钻请求：结果页（WebView 里的 SVG）点中了数据点，交给宿主窗口决定往哪个编辑器插。
/// </summary>
/// <remarks>
/// 【为什么事件里带 <see cref="ChartMarker"/> 而不是直接带字符串】
/// 宿主除了插入文本，还要在状态栏写一句「已把 系列 · 分类：数值 插入编辑器」，
/// 用来证明带走的正是鼠标指着的那个点。两者都从同一份 marker 派生（<see cref="Text"/> /
/// <see cref="Description"/>），格式仍然只在 <see cref="ChartDrillDown"/> 里有一份。
/// </remarks>
public sealed record ChartDrillDownRequest(ChartMarker Marker, ChartInsertKind Kind)
{
    /// <summary>该插入编辑器的文本：分类为 C# 字符串字面量，数值为不变文化的纯数字。</summary>
    public string Text => ChartDrillDown.InsertText(Marker, Kind);

    /// <summary>状态栏用的一句话：与悬浮提示一字不差。</summary>
    public string Description => ChartDrillDown.Describe(Marker);
}
