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
    // 绘制与状态应用：布局缓存、状态落位、指针按下/滚轮、主绘制、悬停层。
    private ChartLayout CurrentLayout() =>
        ChartGeometry.Compute(ChartSpec.Normalize(Spec), Math.Max(Bounds.Width, 120), Math.Max(Bounds.Height, 90), _state);

    private void ApplyState(ChartViewState state)
    {
        if (state == _state)
        {
            return;
        }

        _state = state;

        // 隐藏/缩放之后，原来那条提示指向的点可能已经不在图上了（值被裁到边界外），必须清掉。
        SetHover(null);
        InvalidateVisual();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var position = e.GetPosition(this);

        // 双击复位：不用右键菜单 —— 图表的右键要留给宿主的上下文菜单。
        if (e.ClickCount >= 2)
        {
            ResetView();
            e.Handled = true;
            return;
        }

        if (ClickAt(position.X, position.Y))
        {
            e.Handled = true;
            return;
        }

        // 图例之外再试数据点：Ctrl 带数值、否则带分类（写查询时最常要的就是分类名）。
        // 图例先判：被隐藏的系列仍留在图例里，若先判点会把「点回来」抢成下钻。
        var kind = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? ChartInsertKind.Value : ChartInsertKind.Label;
        if (ActivatePoint(position.X, position.Y, kind))
        {
            e.Handled = true;
        }
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var position = e.GetPosition(this);
        WheelAt(position.X, position.Y, e.Delta.Y);
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 8 || height < 8)
        {
            return;
        }

        var palette = _palette ??= ChartPaletteSet.Resolve(this);
        var canvas = new AvaloniaChartCanvas(context, width, height, palette.Font);

        // 正文与底色用主题色：屏幕上要和周围的卡片融在一起；
        // 而导出 PNG 走 ChartExport.Paint 的固定色（白底/深底），那是文件要跨端一致。
        ChartPainter.Paint(
            canvas,
            Spec,
            palette.Palette,
            palette.ForegroundHex,
            palette.BackgroundHex,
            Loc("Chart.Empty", ChartSvg.EmptyHint),
            Loc("Chart.Radar.Hint", ChartSvg.RadarHint),
            _state);

        // 悬浮层最后画：它在所有图元之上，被数据点压住就看不见了。
        DrawHover(context, width, height, palette);
    }

    /// <summary>悬浮态：命中点加一圈高亮环 + 一张提示卡（系列名 / 分类 / 数值）。</summary>
    /// <remarks>
    /// 只有界面需要这一层：导出的 PNG 是静态图，鼠标划不出提示；SVG 端交给浏览器的
    /// <c>&lt;title&gt;</c> 原生提示，样式不可控但不需要脚本。所以它留在控件里，不进绘制程序。
    /// </remarks>
    private void DrawHover(DrawingContext context, double canvasWidth, double canvasHeight, ChartPaletteSet palette)
    {
        if (_hover is not { } marker)
        {
            return;
        }

        var brush = palette.SeriesBrush(marker.SeriesIndex);
        context.DrawEllipse(null, new Pen(brush, 1.6), new Point(marker.X, marker.Y), 6.5, 6.5);

        var text = new FormattedText(
            HoverText ?? string.Empty,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            palette.BodyFace,
            LabelFontSize,
            palette.Foreground);

        const double padX = 8;
        const double padY = 5;
        var boxWidth = text.Width + (padX * 2);
        var boxHeight = text.Height + (padY * 2);

        // 默认贴在点的上方；上面放不下就翻到下方，再夹进画布 ——
        // 贴着顶边的点如果只会往上弹，提示卡会有一半在控件外。
        var x = Math.Clamp(marker.X - (boxWidth / 2), 2, Math.Max(canvasWidth - boxWidth - 2, 2));
        var y = marker.Y - 10 - boxHeight;
        if (y < 2)
        {
            y = Math.Min(marker.Y + 10, Math.Max(canvasHeight - boxHeight - 2, 2));
        }

        context.FillRectangle(palette.Background, new Rect(x, y, boxWidth, boxHeight), 4);
        context.DrawRectangle(null, new Pen(palette.Grid, 1), new Rect(x, y, boxWidth, boxHeight), 4, 4);
        context.DrawText(text, new Point(x + padX, y + padY));
    }
}
