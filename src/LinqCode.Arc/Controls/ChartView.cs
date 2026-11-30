using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Arc.Rendering;
using LinqCode.Core.Charts;

namespace LinqCode.Arc.Controls;

/// <summary>
/// 图表视图：把 <see cref="ChartSpec"/> 画到 Avalonia 上，并额外承担「悬浮看数值」这一层交互。
/// </summary>
/// <remarks>
/// 本控件<b>不自己画图</b>：几何、颜色、图元顺序全部由内核 <see cref="ChartPainter"/> 给出，
/// 这里只是给它一台 Avalonia 设备（<see cref="AvaloniaChartCanvas"/>）当画布。
/// 于是结果页的 SVG、两端导出的 PNG、屏幕上的自绘是同一份画法 ——
/// 以前这里另写了一遍「网格透明度、面积 18%、图例换行」，改动只改内核时它会悄悄落后。
/// <para>
/// 留在本控件的只有两件东西：<b>主题差异</b>（界面要跟主题色，导出的文件要跨端一致，所以字体与底色分别注入）
/// 和<b>交互层</b>（悬浮高亮环 + 提示卡 + 「点中数据点」的发事件）—— 位图导出里没有鼠标，这两层不该进内核。
/// </para>
/// </remarks>
public sealed partial class ChartView : Control
{
    /// <summary>图表数据。</summary>
    public static readonly StyledProperty<ChartSpec?> SpecProperty =
        AvaloniaProperty.Register<ChartView, ChartSpec?>(nameof(Spec));

    /// <summary>
    /// 点中数据点（下钻）：控件只负责「这是哪个点」，插到编辑器哪里由壳层决定。
    /// </summary>
    /// <remarks>
    /// 用路由事件而不是构造参数传回调：图表是 <c>DataTemplate</c> 里批量生成的，
    /// 一份模板对应无数个实例，没法在创建时各自注入委托。冒泡到主窗口后统一处理，
    /// 分屏（左右两个输出面板）时也自然落在「当前可见的文档」上。
    /// </remarks>
    public static readonly RoutedEvent<ChartPointActivatedEventArgs> PointActivatedEvent =
        RoutedEvent.Register<ChartView, ChartPointActivatedEventArgs>(
            nameof(PointActivated), RoutingStrategies.Bubble);

    /// <summary>悬浮卡的字号：与内核的轴标签同号，提示卡看起来才像图的一部分。</summary>
    private const double LabelFontSize = ChartPainter.AxisFontSize;

    /// <summary>默认高度：与结果块里其它卡片的观感一致，太矮看不出趋势。</summary>
    private const double DefaultHeight = 260;

    private ChartPaletteSet? _palette;

    /// <summary>当前悬浮命中的数据点；<c>null</c> 表示没有提示。</summary>
    private ChartMarker? _hover;

    /// <summary>
    /// 交互状态：隐藏了哪些系列、纵轴放大到几倍。
    /// </summary>
    /// <remarks>
    /// 只属于「这一次看」，不写回 <see cref="Spec"/>：换一次数据就要复位，
    /// 否则脚本重跑后会莫名其妙地少一条线，用户以为是数据丢了。
    /// </remarks>
    private ChartViewState _state = ChartViewState.Default;

    static ChartView()
    {
        AffectsRender<ChartView>(SpecProperty);

        // 换数据后旧提示指向的是上一张图的坐标、旧隐藏项指向的是另一批系列，全部复位。
        SpecProperty.Changed.AddClassHandler<ChartView>((view, _) =>
        {
            view._state = ChartViewState.Default;
            view.SetHover(null);
        });
    }

    public ChartView()
    {
        MinHeight = 120;
        Height = DefaultHeight;

        // 主题切换后重取色：自绘控件不会因为资源变化自动重画，缓存的主题刷子必须一起失效。
        ActualThemeVariantChanged += (_, _) =>
        {
            _palette = null;
            InvalidateVisual();
        };

        // 图例点击 / 滚轮缩放 / 双击复位：三条都只改状态、不改数据。
        PointerPressed += OnPointerPressed;
        PointerWheelChanged += OnPointerWheelChanged;
    }

    public ChartSpec? Spec
    {
        get => GetValue(SpecProperty);
        set => SetValue(SpecProperty, value);
    }

    /// <summary>点中数据点：冒泡给壳层，由它把分类/数值带到编辑器。</summary>
    public event EventHandler<ChartPointActivatedEventArgs>? PointActivated
    {
        add => AddHandler(PointActivatedEvent, value);
        remove => RemoveHandler(PointActivatedEvent, value);
    }

    /// <summary>当前悬浮提示的文案；没有悬浮时为 <c>null</c>。截图脚本据此断言「提示真的出来了」。</summary>
    /// <remarks>
    /// 文案取自 <see cref="ChartPainter.MarkerTooltip"/>，与 SVG 的 <c>&lt;title&gt;</c> 同源：
    /// 两处各拼一次「系列 · 分类：数值」，迟早一处写成半角冒号、另一处写成全角。
    /// </remarks>
    internal string? HoverText => ChartPainter.MarkerTooltip(_hover);
}
