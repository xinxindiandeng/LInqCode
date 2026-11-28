using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Controls;

/// <summary>
/// 语法树关系图：自绘分层树（连线 + 箭头 + 圆角方框）、滚轮缩放、拖动平移、
/// 点方框与表格/属性面板三方联动，双击方框展开或折叠子树。
/// </summary>
/// <remarks>
/// 数据只进不出（<see cref="SetNodes"/>），交互通过 <see cref="NodeActivated"/> /
/// <see cref="NodeToggled"/> 交回宿主；几何（布局 + 视口）全在服务层，
/// 这里只负责「把数字画出来」和「把鼠标坐标换算成内容坐标」。
/// </remarks>
public sealed class SyntaxGraphView : Control
{
    /// <summary>高亮哪一个方框（行号，<c>-1</c> 为无）。换值会自动滚到视野内。</summary>
    public static readonly StyledProperty<int> SelectedRowIndexProperty =
        AvaloniaProperty.Register<SyntaxGraphView, int>(nameof(SelectedRowIndex), -1);

    private const double LabelFontSize = 11;
    private const double BoxRadius = 3;
    private const double ArrowHalfWidth = 3.4;
    private const double ArrowHeight = 4.6;
    private const string EmptyTextFallback = "没有可绘制的关系图。";

    private static readonly Typeface MonoTypeface = new("Cascadia Mono, Consolas");
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private static readonly Cursor PanCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor ArrowCursor = new(StandardCursorType.Arrow);

    /// <summary>折叠三角的基准几何（原点在左端点），绘制时按节点位置平移。</summary>
    private static readonly StreamGeometry CollapsedMarkGeometry = CreateCollapsedMarkGeometry();

    private readonly Dictionary<string, FormattedText> _labels = new(StringComparer.Ordinal);

    /// <summary>按（颜色, 线宽）缓存画笔：拖动/缩放每帧重画，几百个方框就是几百个临时对象。</summary>
    private readonly Dictionary<(IBrush Brush, double Thickness), Pen> _pens = [];

    private readonly SyntaxGraphViewport _viewport = new();
    private SyntaxGraphLayout _layout = SyntaxGraphLayout.Empty;
    private SyntaxGraphPalette? _palette;
    private int _hoverRow = -1;
    private bool _panning;
    private Point _panStart;
    private double _panOriginX;
    private double _panOriginY;

    public SyntaxGraphView()
    {
        ClipToBounds = true;
        Focusable = true;

        // 配色是从主题字典里取的（不是绑定），切主题要自己把缓存作废。
        ActualThemeVariantChanged += (_, _) =>
        {
            _palette = null;
            _pens.Clear();
            InvalidateVisual();
        };
    }

    /// <summary>单击方框：宿主据此同步表格选中与属性面板。</summary>
    public event EventHandler<int>? NodeActivated;

    /// <summary>双击方框：宿主据此展开/折叠该子树。</summary>
    public event EventHandler<int>? NodeToggled;

    public event EventHandler? ZoomChanged;

    public int SelectedRowIndex
    {
        get => GetValue(SelectedRowIndexProperty);
        set => SetValue(SelectedRowIndexProperty, value);
    }

    public double Zoom => _viewport.Scale;

    public bool IsEmpty => _layout.IsEmpty;

    /// <summary>当前图的方框数（验收脚本用：0 说明没画出来）。</summary>
    public int BoxCount => _layout.Boxes.Count;

    /// <summary>替换整张图：重新布局并按当前视口自适应缩放。</summary>
    public void SetNodes(IReadOnlyList<SyntaxGraphNode> nodes)
    {
        _layout = SyntaxGraphLayout.Build(nodes, MeasureLabel);
        _labels.Clear();
        _hoverRow = -1;
        FitToView();
    }

    public void FitToView()
    {
        _viewport.Fit(
            _layout.IsEmpty ? 0 : _layout.ExtentWidth,
            _layout.IsEmpty ? 0 : _layout.ExtentHeight,
            Bounds.Width,
            Bounds.Height);

        // 整棵树比视口大得多时（25% 也放不下），左上角对齐只会让人看到一堆碎方框，
        // 改成锚在根节点上：至少能看出这是棵什么树，再自己折叠或缩放。
        if (!_layout.IsEmpty
            && (_layout.ExtentWidth * _viewport.Scale > Bounds.Width
                || _layout.ExtentHeight * _viewport.Scale > Bounds.Height)
            && _layout.BoundsOf(_layout.RootRowIndex) is { } root)
        {
            _viewport.CenterContent(root.CenterX, root.Y, Bounds.Width, Bounds.Height);
        }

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

    /// <summary>把某行的方框带回视口（已在视口内则不动，避免点击时画面跳）。</summary>
    public void RevealRow(int rowIndex)
    {
        if (_layout.BoundsOf(rowIndex) is { } box && _viewport.Reveal(box, Bounds.Width, Bounds.Height))
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        var palette = _palette ??= SyntaxGraphPalette.Resolve(this);
        var size = Bounds.Size;
        context.FillRectangle(palette.Background, new Rect(size));

        if (_layout.IsEmpty)
        {
            DrawCentered(
                context,
                palette.MutedText,
                ArcLocalizationHub.Current?["Results.Syntax.Graph.Empty"] ?? EmptyTextFallback,
                size);
            return;
        }

        using (context.PushClip(new Rect(size)))
        using (context.PushTransform(new Matrix(
            _viewport.Scale,
            0,
            0,
            _viewport.Scale,
            _viewport.OffsetX,
            _viewport.OffsetY)))
        {
            DrawConnectors(context, palette);
            DrawBoxes(context, palette);
        }
    }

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

    private void ZoomAtCenter(double factor)
    {
        if (_layout.IsEmpty)
        {
            return;
        }

        if (_viewport.ZoomAt(Bounds.Width / 2, Bounds.Height / 2, factor))
        {
            ZoomChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    private bool TryHit(Point screen, out SyntaxGraphBox box) =>
        _layout.TryHitTest(
            _viewport.ToContentX(screen.X),
            _viewport.ToContentY(screen.Y),
            out box);

    /// <summary>父子连线 + 指向子节点的箭头：一次遍历画完，不必为每条线单独建图元。</summary>
    private void DrawConnectors(DrawingContext context, SyntaxGraphPalette palette)
    {
        var pen = PenFor(palette.Edge, 1);
        var arrows = new StreamGeometry();
        using (var arrow = arrows.Open())
        {
            foreach (var edge in _layout.Edges)
            {
                var elbowY = edge.ElbowY;
                context.DrawLine(pen, new Point(edge.StartX, edge.StartY), new Point(edge.StartX, elbowY));
                context.DrawLine(pen, new Point(edge.StartX, elbowY), new Point(edge.EndX, elbowY));
                context.DrawLine(pen, new Point(edge.EndX, elbowY), new Point(edge.EndX, edge.EndY));

                arrow.BeginFigure(
                    new Point(edge.EndX - ArrowHalfWidth, edge.EndY - ArrowHeight),
                    isFilled: true);
                arrow.LineTo(new Point(edge.EndX + ArrowHalfWidth, edge.EndY - ArrowHeight));
                arrow.LineTo(new Point(edge.EndX, edge.EndY));
                arrow.EndFigure(true);
            }
        }

        context.DrawGeometry(palette.Edge, null, arrows);
    }

    private void DrawBoxes(DrawingContext context, SyntaxGraphPalette palette)
    {
        foreach (var box in _layout.Boxes)
        {
            var role = box.Node.Role;
            var isSelected = box.Node.RowIndex == SelectedRowIndex;
            var isHover = box.Node.RowIndex == _hoverRow;
            var border = isSelected || isHover ? palette.Selection : palette.BorderOf(role);
            var pen = PenFor(border, isSelected ? 1.8 : isHover ? 1.3 : 1.0);
            context.DrawRectangle(
                palette.FillOf(role),
                pen,
                new Rect(box.X, box.Y, box.Width, box.Height),
                BoxRadius,
                BoxRadius);

            var label = Label(box.Node.Label, palette.TextOf(role));
            // 折叠的节点右侧要留出小三角的位置，否则文字会压到三角上。
            var reserved = box.Node.HasChildren && !box.Node.IsExpanded ? 18 : 8;
            label.MaxTextWidth = Math.Max(8, box.Width - reserved);
            // 只给宽度约束的话，多出来的字会折到第二行、跑到 20 高的方框外面（截图里方框右下角
            // 那个孤零零的字符就是它）。给高度约束 + 裁剪双保险：前者让排版只出一行，
            // 后者兜住高 DPI 下行高变大、一行都放不下的情况。
            label.MaxTextHeight = box.Height + 6;
            label.Trimming = TextTrimming.CharacterEllipsis;
            using (context.PushClip(new Rect(box.X + 3, box.Y, Math.Max(1, box.Width - 6), box.Height)))
            {
                context.DrawText(label, new Point(box.X + 5, box.Y + ((box.Height - label.Height) / 2)));
            }

            if (box.Node.HasChildren && !box.Node.IsExpanded)
            {
                DrawCollapsedMark(context, box, border);
            }
        }
    }

    /// <summary>折叠节点右侧的小三角：提示「还有子项未展开」。</summary>
    private static void DrawCollapsedMark(DrawingContext context, SyntaxGraphBox box, IBrush brush)
    {
        var centerY = box.Y + (box.Height / 2);
        var right = box.Right - 6;
        // 三角形只有一种形状、位置每帧都变：基准几何建一次，绘制时平移。原来的写法每帧
        // 新建 StreamGeometry + 三条线段，391 个折叠节点就是 391 个临时图元。
        using (context.PushTransform(Matrix.CreateTranslation(right - 3, centerY - 2.4)))
        {
            context.DrawGeometry(brush, null, CollapsedMarkGeometry);
        }
    }

    private static StreamGeometry CreateCollapsedMarkGeometry()
    {
        var mark = new StreamGeometry();
        using (var figure = mark.Open())
        {
            figure.BeginFigure(new Point(0, 0), isFilled: true);
            figure.LineTo(new Point(6, 0));
            figure.LineTo(new Point(3, 5));
            figure.EndFigure(true);
        }

        return mark;
    }

    /// <summary>按（颜色, 线宽）复用的画笔；主题切换时缓存由 <see cref="ActualThemeVariantChanged"/> 清空。</summary>
    private Pen PenFor(IBrush brush, double thickness)
    {
        if (_pens.TryGetValue((brush, thickness), out var cached))
        {
            return cached;
        }

        var pen = new Pen(brush, thickness);
        _pens[(brush, thickness)] = pen;
        return pen;
    }

    /// <summary>标签按文字缓存：拖动与缩放时同一批标签反复画，别每次都重新排版。</summary>
    private FormattedText Label(string text, IBrush foreground)
    {
        if (_labels.TryGetValue(text, out var cached))
        {
            cached.SetForegroundBrush(foreground);
            return cached;
        }

        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            MonoTypeface,
            LabelFontSize,
            foreground);
        _labels[text] = formatted;
        return formatted;
    }

    /// <summary>按真实字体测量标签宽度：方框宽度与文字同源，避免估算偏差挤出省略号。</summary>
    /// <remarks>
    /// 留 24px 余量（左右各 5px 内边距 + 边框 + 四舍五入）：量出来的宽度和真正排版时的宽度
    /// 只要差一两个像素，文字就会折行或被裁掉半个字。
    /// </remarks>
    private double MeasureLabel(string text)
    {
        var formatted = Label(text, Brushes.Black);
        formatted.MaxTextWidth = 10000;
        formatted.Trimming = TextTrimming.None;
        return Math.Clamp(
            formatted.Width + 24,
            SyntaxGraphLayout.MinBoxWidth,
            SyntaxGraphLayout.MaxBoxWidth);
    }

    private static void DrawCentered(DrawingContext context, IBrush brush, string text, Size viewport)
    {
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            12,
            brush);
        context.DrawText(
            formatted,
            new Point(
                Math.Max(12, (viewport.Width - formatted.Width) / 2),
                Math.Max(12, (viewport.Height - formatted.Height) / 2)));
    }
}

/// <summary>
/// 关系图配色：节点=蓝、标记=红、琐碎=灰（与表格里「种类」的观感对应）。
/// 全部从主题资源取，取不到才用兜底色 —— 硬编码会让深色主题下出现白底黑字。
/// </summary>
internal sealed record SyntaxGraphPalette(
    IBrush Background,
    IBrush Edge,
    IBrush NodeFill,
    IBrush NodeBorder,
    IBrush NodeText,
    IBrush TokenFill,
    IBrush TokenBorder,
    IBrush TokenText,
    IBrush TriviaFill,
    IBrush TriviaBorder,
    IBrush TriviaText,
    IBrush Selection,
    IBrush MutedText)
{
    public static SyntaxGraphPalette Resolve(Control owner) => new(
        Get(owner, "SyntaxGraphBackgroundBrush", "#FFFFFFFF"),
        Get(owner, "SyntaxGraphEdgeBrush", "#FFB9C9D8"),
        Get(owner, "SyntaxNodeFillBrush", "#FFEAF3FC"),
        Get(owner, "SyntaxNodeBorderBrush", "#FFA9CDEB"),
        Get(owner, "SyntaxNodeTextBrush", "#FF14406B"),
        Get(owner, "SyntaxTokenFillBrush", "#FFFDECEC"),
        Get(owner, "SyntaxTokenBorderBrush", "#FFEBB8B8"),
        Get(owner, "SyntaxTokenTextBrush", "#FFA31515"),
        Get(owner, "SyntaxTriviaFillBrush", "#FFF4F4F4"),
        Get(owner, "SyntaxTriviaBorderBrush", "#FFDCDCDC"),
        Get(owner, "SyntaxTriviaTextBrush", "#FF6E6E6E"),
        Get(owner, "DisassemblySelectionBrush", "#FF2B8CE0"),
        Get(owner, "MutedTextBrush", "#FF808080"));

    public IBrush FillOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenFill,
        SyntaxNodeRole.Trivia => TriviaFill,
        _ => NodeFill,
    };

    public IBrush BorderOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenBorder,
        SyntaxNodeRole.Trivia => TriviaBorder,
        _ => NodeBorder,
    };

    public IBrush TextOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenText,
        SyntaxNodeRole.Trivia => TriviaText,
        _ => NodeText,
    };

    /// <remarks>
    /// 取色必须带上 <see cref="StyledElement.ActualThemeVariant"/>：这套刷子放在
    /// <c>Styles.Resources</c> 的 <c>ThemeDictionaries</c> 里，不带变体查出来的永远是最先命中的那一份，
    /// 深色主题下就会画出一整块白底（自绘控件最典型的「一半在旧主题里」）。
    /// </remarks>
    private static IBrush Get(Control owner, string key, string fallback) =>
        owner.TryFindResource(key, owner.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : new SolidColorBrush(Color.Parse(fallback));
}
