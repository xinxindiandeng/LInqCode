using Avalonia.Markup.Xaml;
using Lp.Localization;

namespace Lp.Arc.Localization;

/// <summary>
/// 新前端的取词入口：与 WPF 版的 LocalizationHub 同一个套路，但不引用 Lp.UI。
/// </summary>
/// <remarks>
/// WPF 的 <c>LocalizationHub.Current</c> 定义在 Lp.UI 里，而 Arc 按 AC-ARCH-06 不能引用它；
/// 这里只放一个静态指针，由 App 在启动时把 <see cref="Localizer"/> 装进来。
/// </remarks>
public static class ArcLocalizationHub
{
    public static ILocalizer? Current { get; set; }
}

/// <summary>XAML 取词：{loc:Loc Key=Menu.File.New}。</summary>
public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key) => Key = key;

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        ArcLocalizationHub.Current?[Key] ?? Key;
}
