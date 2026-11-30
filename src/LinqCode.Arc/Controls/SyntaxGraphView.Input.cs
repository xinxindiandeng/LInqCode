using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Controls;

public sealed partial class SyntaxGraphView : Control
{
    // 输入：指针按下/移动/抬起/滚轮与尺寸变化。平移状态机跨越四个指针事件，不能拆开。
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SelectedRowIndexProperty)
        {
            return;
        }

        if (change.NewValue is int row && row >= 0)
        {
            RevealRow(row);
        }

        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);

        // 用户没手动缩放过，窗口一变就重新适应；手动调过就尊重他的视口。
        if (!_viewport.IsUserAdjusted)
        {
            FitToView();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        if (TryHit(point.Position, out var box))
        {
            SelectedRowIndex = box.Node.RowIndex;
            NodeActivated?.Invoke(this, box.Node.RowIndex);
            if (e.ClickCount == 2 && box.Node.HasChildren)
            {
                NodeToggled?.Invoke(this, box.Node.RowIndex);
            }

            e.Handled = true;
            return;
        }

        _panning = true;
        _panStart = point.Position;
        _panOriginX = _viewport.OffsetX;
        _panOriginY = _viewport.OffsetY;
        e.Pointer.Capture(this);
        Cursor = PanCursor;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_panning)
        {
            return;
        }

        _panning = false;
        e.Pointer.Capture(null);
        Cursor = ArrowCursor;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_panning)
        {
            _viewport.PanTo(
                _panOriginX + (position.X - _panStart.X),
                _panOriginY + (position.Y - _panStart.Y));
            InvalidateVisual();
            return;
        }

        var row = TryHit(position, out var box) ? box.Node.RowIndex : -1;
        if (row == _hoverRow)
        {
            return;
        }

        _hoverRow = row;
        ToolTip.SetTip(this, row >= 0 ? box.Node.Detail : null);
        Cursor = row >= 0 ? HandCursor : ArrowCursor;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hoverRow < 0)
        {
            return;
        }

        _hoverRow = -1;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!_layout.IsEmpty)
        {
            var position = e.GetPosition(this);
            if (_viewport.ZoomAt(position.X, position.Y, e.Delta.Y > 0 ? 1.12 : 1 / 1.12))
            {
                ZoomChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
        }

        e.Handled = true;
    }
}
