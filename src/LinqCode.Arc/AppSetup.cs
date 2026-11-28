using Avalonia;
using Avalonia.Fonts.Inter;
using TKCode.Arc;
using TKCode.Arc.Fonts;

namespace LinqCode.Arc;

/// <summary>
/// Avalonia 与 Arc 的装配，集中在一处：桌面宿主、离屏截图和测试都从这里起步。
/// </summary>
/// <remarks>
/// Arc 不需要 <c>App.axaml</c> 里的样式清单：<c>UseArc(...)</c> 会把令牌、主题文件与控件模板一次性注册进来，
/// 其中就包含 Avalonia 基础控件的样式，因此不引 Fluent 主题也不会出现「白底黑字」的裸控件。
/// </remarks>
public static class AppSetup
{
    /// <summary>字体 + Arc 控件 + 首帧主题。</summary>
    public static AppBuilder UseArcApp(this AppBuilder builder) =>
        builder.WithInterFont()  // 正文用 Inter
               .WithArcFonts()   // 展示字体 Geist、代码字体 Geist Mono
               .UseArc(arc => arc
                   .UseArcControls()
                   // 跟随系统深浅色；强调色取中性，把注意力留给代码与结果。
                   .WithTheme(theme => theme
                       .Appearance(ArcAppearance.System)
                       .Accent(ArcAccentPreset.Neutral)));
}
