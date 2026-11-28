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
public sealed class ChartView : Control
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

    private static string Loc(string key, string fallback)
    {
        var hub = Localization.ArcLocalizationHub.Current;
        return hub?[key] ?? fallback;
    }
}

/// <summary>
/// 「点中了一个数据点」这件事：哪个点、带分类还是带数值。
/// </summary>
/// <remarks>
/// 事件参数里直接给出 <see cref="Text"/>（而不是让每个订阅者自己拼）：
/// 插入文本的格式只有一个来源 <see cref="ChartDrillDown.InsertText"/>，
/// 否则 Arc 插 <c>"三月"</c>、WPF 插 <c>三月</c> 这种差异会一直存在到用户发现代码编译不过。
/// </remarks>
public sealed class ChartPointActivatedEventArgs : RoutedEventArgs
{
    public ChartPointActivatedEventArgs(RoutedEvent routedEvent, ChartMarker marker, ChartInsertKind kind)
        : base(routedEvent)
    {
        Marker = marker;
        Kind = kind;
    }

    /// <summary>被点中的数据点（含系列名、分类名、数值、是否读次轴）。</summary>
    public ChartMarker Marker { get; }

    /// <summary>这次带的是分类还是数值。</summary>
    public ChartInsertKind Kind { get; }

    /// <summary>该插入编辑器的文本（分类已转成 C# 字符串字面量）。</summary>
    public string Text => ChartDrillDown.InsertText(Marker, Kind);

    /// <summary>状态栏用的一句话：与悬浮提示同源，证明带走的正是鼠标指着的那个点。</summary>
    public string Description => ChartDrillDown.Describe(Marker);
}

/// <summary>
/// 界面侧的一小撮主题取值：正文色、卡片底、网格线，加上给绘制程序用的十六进制串。
/// </summary>
/// <remarks>
/// 系列色不在这里另存一份 —— 直接用内核 <see cref="ChartPalette"/> 的十六进制表，
/// 这样「屏幕上的点」与「导出图里的点」不可能出现两个蓝。
/// </remarks>
internal sealed record ChartPaletteSet(
    IBrush Foreground,
    IBrush Background,
    IBrush Grid,
    string ForegroundHex,
    string BackgroundHex,
    IReadOnlyList<string> Palette,
    FontFamily Font,
    Typeface BodyFace)
{
    /// <summary>按系列下标取画刷：悬浮高亮环用，颜色与数据点同源。</summary>
    public IBrush SeriesBrush(int index) => new SolidColorBrush(Color.Parse(ChartPalette.Pick(Palette, index)));

    public static ChartPaletteSet Resolve(Control owner)
    {
        var dark = owner.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var foreground = Fill(owner, "ForegroundBrush", dark ? "#FFE6EDF3" : "#FF1F2328");
        var background = Fill(owner, "PanelAltBrush", dark ? "#FF1B1F24" : "#FFF6F8FA");

        // 界面跟随主题字体（Arc 要能跑在 macOS/Linux，写死 Windows 字体名会退方框）；
        // 导出的 PNG 则固定用内核字体栈，保证两端导出的文件同字形。
        var font = ResolveFont(owner);

        return new ChartPaletteSet(
            foreground,
            background,
            // 网格线/提示卡边框：主题里没有「半透明线」这一档，按明暗各写一个（与原自绘一致）。
            new SolidColorBrush(Color.Parse(dark ? "#33FFFFFF" : "#1F1F2328")),
            ToHex(foreground, dark ? "#E6EDF3" : "#1F2328"),
            ToHex(background, dark ? "#1B1F24" : "#F6F8FA"),
            ChartPalette.For(dark),
            font,
            new Typeface(font, FontStyle.Normal, FontWeight.Normal));
    }

    /// <summary>取主题里的界面字体：Arc 要跨平台，写死 Windows 字体名在缺字体的机器上会退回方框。</summary>
    private static FontFamily ResolveFont(Control owner) =>
        owner.TryFindResource("UiFontFamily", owner.ActualThemeVariant, out var value) && value is FontFamily family
            ? family
            : FontFamily.Default;

    /// <summary>
    /// 把主题刷子换成绘制程序认识的十六进制串。
    /// </summary>
    /// <remarks>
    /// 带 <c>#AARRGGBB</c> 前缀（Avalonia 的 <see cref="Color.ToString()"/> 就是这样），
    /// Avalonia 设备侧 <c>Color.Parse</c> 能吃；不要拿去拼 SVG —— SVG 的属性不认 8 位 ARGB。
    /// </remarks>
    private static string ToHex(IBrush brush, string fallback) =>
        brush is ISolidColorBrush solid ? solid.Color.ToString() : fallback;

    /// <summary>
    /// 取主题色。必须带 <see cref="StyledElement.ActualThemeVariant"/>：
    /// 这批刷子放在 <c>ThemeDictionaries</c> 里，不带变体查出来永远是先命中的那一份。
    /// </summary>
    private static IBrush Fill(Control owner, string key, string fallback) =>
        owner.TryFindResource(key, owner.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : new SolidColorBrush(Color.Parse(fallback));
}
