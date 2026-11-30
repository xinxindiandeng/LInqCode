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
