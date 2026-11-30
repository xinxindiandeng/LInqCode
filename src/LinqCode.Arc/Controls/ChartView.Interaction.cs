using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Arc.Rendering;
using LinqCode.Core.Charts;

namespace LinqCode.Arc.Controls;

public sealed partial class ChartView : Control
{
    // 交互：点击选中、滚轮缩放、图例隐藏、点位插入。全部收敛到 ApplyState 一个入口。
    /// <summary>被隐藏的系列数（离屏验收用：光看截图分不清「线被藏了」与「线没画出来」）。</summary>
    internal int HiddenSeriesCount => _state.HiddenSeries.Count;

    /// <summary>当前纵轴放大倍数。</summary>
    internal double ZoomLevel => _state.Zoom;

    /// <summary>
    /// 在 (<paramref name="x"/>, <paramref name="y"/>) 点一下；命中图例就切换那一项。返回是否命中。
    /// </summary>
    /// <remarks>
    /// 与真实点击走同一条路径（<see cref="OnPointerPressed"/> 也调它）：
    /// headless 平台没有真指针，截图脚本靠它验「点图例能不能把线藏起来」。
    /// </remarks>
    internal bool ClickAt(double x, double y)
    {
        if (ChartInteraction.HitLegend(CurrentLayout(), x, y) is not { } item)
        {
            return false;
        }

        ApplyState(ChartInteraction.ToggleLegend(_state, item));
        return true;
    }

    /// <summary>在 (<paramref name="x"/>, <paramref name="y"/>) 滚一格：围绕该高度缩放纵轴。</summary>
    internal void WheelAt(double x, double y, double delta) =>
        ApplyState(ChartInteraction.Zoom(
            _state,
            ChartInteraction.FactorFor(delta),
            ChartInteraction.AnchorAt(CurrentLayout(), y)));

    /// <summary>
    /// 在 (<paramref name="x"/>, <paramref name="y"/>) 点一下数据点（下钻）。返回是否命中。
    /// </summary>
    /// <remarks>
    /// 判定在内核 <see cref="ChartDrillDown.HitPoint"/>：命中半径、饼图扇形的角度算法都与悬浮提示共用一套，
    /// 于是「悬浮能看到值的地方」和「点下去能带走值的地方」天然是同一片区域。
    /// 真实点击（<see cref="OnPointerPressed"/>）与截图脚本走同一条路径。
    /// </remarks>
    internal bool ActivatePoint(double x, double y, ChartInsertKind kind)
    {
        if (ChartDrillDown.HitPoint(CurrentLayout(), x, y) is not { } marker)
        {
            return false;
        }

        RaiseEvent(new ChartPointActivatedEventArgs(PointActivatedEvent, marker, kind));
        return true;
    }

    /// <summary>第 <paramref name="index"/> 个可命中数据点（截图脚本用来真点一下）。</summary>
    internal ChartMarker? MarkerAt(int index)
    {
        var markers = CurrentLayout().Markers;
        return index >= 0 && index < markers.Count ? markers[index] : null;
    }

    /// <summary>第 <paramref name="index"/> 个图例项的中心（截图脚本用来"点一下"）。</summary>
    internal (double X, double Y)? LegendCenter(int index) =>
        CurrentLayout().LegendItems.ElementAtOrDefault(index) is { } item
            ? (item.Rect.CenterX, item.Rect.CenterY)
            : null;

    /// <summary>复位：清隐藏、缩放回 1。</summary>
    internal void ResetView() => ApplyState(ChartInteraction.Reset());
}
