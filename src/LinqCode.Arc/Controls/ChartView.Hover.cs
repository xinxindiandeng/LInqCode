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
    // 悬停：按命中顺序挑标记 → 设置/清除悬停 → 指针事件转发。
    /// <summary>
    /// 把「指针在 (x, y)」这件事喂给控件。<c>null</c> 表示指针离开。
    /// </summary>
    /// <remarks>
    /// 单独抽出来是为了让离屏截图能验：headless 平台没有真实指针，
    /// 直接调用本方法走的是与 <see cref="OnPointerMoved"/> 完全相同的一条路径。
    /// </remarks>
    internal void HoverAt(double? x, double? y)
    {
        if (x is not { } px || y is not { } py || Bounds.Width < 8 || Bounds.Height < 8)
        {
            SetHover(null);
            return;
        }

        var layout = ChartGeometry.Compute(ChartSpec.Normalize(Spec), Bounds.Width, Bounds.Height);
        SetHover(layout.Kind == ChartKind.Pie ? null : ChartGeometry.HitTest(layout, px, py));
    }

    /// <summary>
    /// 截图脚本用：把提示落在第一个数据点上，返回文案与坐标。
    /// </summary>
    /// <remarks>走 <see cref="HoverAt"/>，与真实指针同一条路径；没有数据点时返回 <c>null</c>。</remarks>
    internal (string? Text, double X, double Y)? HoverFirstMarker() =>
        HoverMarker(layout => layout.Markers.Count > 0 ? layout.Markers[0] : null);

    /// <summary>
    /// 截图脚本用：把提示落在第一个<b>次轴</b>数据点上。
    /// </summary>
    /// <remarks>
    /// 单独一个入口而不是给 <see cref="HoverFirstMarker"/> 加参数：双轴图里第一个点总是主轴那条，
    /// 用第一个点验「右轴算对了」等于没验 —— 刻度算错时主轴的点照样在那里。
    /// </remarks>
    internal (string? Text, double X, double Y)? HoverSecondaryMarker() =>
        HoverMarker(layout => layout.Markers.FirstOrDefault(marker => marker.Secondary));

    private (string? Text, double X, double Y)? HoverMarker(Func<ChartLayout, ChartMarker?> pick)
    {
        if (Bounds.Width < 8 || Bounds.Height < 8)
        {
            return null;
        }

        var layout = ChartGeometry.Compute(ChartSpec.Normalize(Spec), Bounds.Width, Bounds.Height);
        if (pick(layout) is not { } marker)
        {
            return null;
        }

        HoverAt(marker.X, marker.Y);
        return (HoverText, marker.X, marker.Y);
    }

    private void SetHover(ChartMarker? marker)
    {
        if (Equals(marker, _hover))
        {
            return;
        }

        _hover = marker;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        HoverAt(position.X, position.Y);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HoverAt(null, null);
    }
}
