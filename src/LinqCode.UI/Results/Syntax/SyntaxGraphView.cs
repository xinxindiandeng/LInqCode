using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Results;

/// <summary>
/// 语法树关系图：自绘分层树 + 滚轮缩放 + 拖动平移，点击方框与表格、属性面板三方联动。
/// 数据只进不出（<see cref="SetScene"/>），交互通过 <see cref="NodeActivated"/> /
/// <see cref="NodeToggled"/> 交回宿主；坐标换算交给 <see cref="SyntaxGraphViewport"/>。
/// </summary>
public sealed class SyntaxGraphView : FrameworkElement
{
    public static readonly DependencyProperty SelectedRowIndexProperty = DependencyProperty.Register(
        nameof(SelectedRowIndex),
        typeof(int),
        typeof(SyntaxGraphView),
        new FrameworkPropertyMetadata(-1, OnSelectedRowIndexChanged));

    private readonly SyntaxGraphRenderer _renderer = new();
    private readonly SyntaxGraphViewport _viewport = new();
    private SyntaxGraphPalette? _palette;
    private SyntaxGraphLayout _layout = SyntaxGraphLayout.Empty;
    private int _hoverRow = -1;
    private bool _panning;
    private Point _panStart;
    private Vector _panOrigin;

    public SyntaxGraphView()
    {
        ClipToBounds = true;
        Focusable = true;
        SnapsToDevicePixels = true;
        // 成对订阅：构造期就挂到静态事件上、只在 Unloaded 退订，会让「建过但从未显示」的视图
        // 永远被 ThemeManager 引用着（静态事件是根），每换一次主题还白刷一遍。
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>单击方框：宿主据此同步表格选中行与属性面板。</summary>
    public event EventHandler<SyntaxGraphNodeEventArgs>? NodeActivated;

    /// <summary>双击方框：宿主据此展开/折叠该子树。</summary>
    public event EventHandler<SyntaxGraphNodeEventArgs>? NodeToggled;

    public event EventHandler? ZoomChanged;

    public int SelectedRowIndex
    {
        get => (int)GetValue(SelectedRowIndexProperty);
        set => SetValue(SelectedRowIndexProperty, value);
    }

    public double Zoom => _viewport.Scale;

    public bool IsEmpty => _layout.IsEmpty;

    /// <summary>替换整张图：重新布局并按当前视口自适应缩放。</summary>
    public void SetScene(IReadOnlyList<SyntaxGraphInput> inputs)
    {
        _layout = SyntaxGraphLayout.Build(
            inputs,
            label => _renderer.MeasureLabel(label, VisualTreeHelper.GetDpi(this).PixelsPerDip));
        _renderer.Reset();
        _hoverRow = -1;
        FitToView();
    }

    public void FitToView()
    {
        _viewport.Fit(_layout.IsEmpty ? default : _layout.Extent, RenderSize);
        ZoomChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void ZoomIn() => ZoomAtCenter(1.15);

    public void ZoomOut() => ZoomAtCenter(1 / 1.15);

    public void ResetZoom()
    {
        _viewport.Reset();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    /// <summary>把某行的方框带回视口（已在视口内则不动）。</summary>
    public void RevealRow(int rowIndex)
    {
        if (_viewport.Reveal(_layout.BoundsOf(rowIndex), RenderSize))
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var palette = _palette ??= SyntaxGraphPalette.Resolve(this);
        drawingContext.DrawRectangle(palette.Background, null, new Rect(RenderSize));

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_layout.IsEmpty)
        {
            _renderer.Draw(drawingContext, _layout, palette, -1, -1, pixelsPerDip, RenderSize, EmptyText());
            return;
        }

        drawingContext.PushTransform(_viewport.Transform);
        _renderer.Draw(
            drawingContext, _layout, palette, SelectedRowIndex, _hoverRow, pixelsPerDip, RenderSize, EmptyText());
        drawingContext.Pop();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (!_viewport.IsUserAdjusted)
        {
            FitToView();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _renderer.Reset();
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var point = e.GetPosition(this);
        if (TryHit(point, out var box))
        {
            SelectedRowIndex = box.Input.RowIndex;
            NodeActivated?.Invoke(this, new SyntaxGraphNodeEventArgs(box.Input.RowIndex));
            if (e.ClickCount == 2 && box.Input.HasChildren)
            {
                NodeToggled?.Invoke(this, new SyntaxGraphNodeEventArgs(box.Input.RowIndex));
            }

            e.Handled = true;
            return;
        }

        _panning = true;
        _panStart = point;
        _panOrigin = _viewport.Offset;
        CaptureMouse();
        Cursor = Cursors.SizeAll;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_panning)
        {
            return;
        }

        _panning = false;
        ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (_panning)
        {
            _viewport.PanTo(_panOrigin + (point - _panStart));
            InvalidateVisual();
            return;
        }

        var row = TryHit(point, out var box) ? box.Input.RowIndex : -1;
        if (row == _hoverRow)
        {
            return;
        }

        _hoverRow = row;
        ToolTip = row >= 0 ? box.Input.Detail : null;
        Cursor = row >= 0 ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverRow < 0)
        {
            return;
        }

        _hoverRow = -1;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!_layout.IsEmpty && _viewport.ZoomAt(e.GetPosition(this), e.Delta > 0 ? 1.12 : 1 / 1.12))
        {
            ZoomChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }

        e.Handled = true;
    }

    private void ZoomAtCenter(double factor)
    {
        if (_layout.IsEmpty)
        {
            return;
        }

        if (_viewport.ZoomAt(new Point(RenderSize.Width / 2, RenderSize.Height / 2), factor))
        {
            ZoomChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    private bool TryHit(Point screen, out SyntaxGraphBox box) =>
        _layout.TryHitTest(_viewport.ToContent(screen), out box);

    private static void OnSelectedRowIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (SyntaxGraphView)d;
        if (e.NewValue is int row && row >= 0)
        {
            view.RevealRow(row);
        }

        view.InvalidateVisual();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        _palette = SyntaxGraphPalette.Resolve(this);
        InvalidateVisual();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 先减后加：从缓存里换回可视树时 Loaded 会再来一次，直接 += 会挂两份。
        ThemeManager.ThemeChanged -= OnThemeChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
        _palette = SyntaxGraphPalette.Resolve(this);
        InvalidateVisual();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ThemeManager.ThemeChanged -= OnThemeChanged;

    private static string EmptyText() =>
        LocalizationHub.Current?["Results.Syntax.Graph.Empty"] ?? "没有可绘制的关系图。";
}

/// <summary>关系图节点事件的载荷：被点击的语法树行号。</summary>
public sealed class SyntaxGraphNodeEventArgs : EventArgs
{
    public SyntaxGraphNodeEventArgs(int rowIndex) => RowIndex = rowIndex;

    public int RowIndex { get; }
}
