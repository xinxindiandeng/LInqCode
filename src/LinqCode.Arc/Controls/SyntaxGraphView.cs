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
public sealed partial class SyntaxGraphView : Control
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
}
