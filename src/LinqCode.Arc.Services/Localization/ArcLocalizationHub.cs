using LinqCode.Localization;

namespace LinqCode.Arc.Localization;

/// <summary>
/// Arc 的取词入口：与 WPF 版的 LocalizationHub 同一个套路，但不引用 LinqCode.UI。
/// </summary>
/// <remarks>
/// WPF 的 <c>LocalizationHub.Current</c> 定义在 LinqCode.UI 里，而 Arc 按 AC-ARCH-06 不能引用它；
/// 这里只放一个静态指针，由 App 在启动时把 <see cref="Localizer"/> 装进来。
/// 类型物理上放在 LinqCode.Arc.Services，是为了让输出面板等模型层也能取词（页签标题、空态提示），
/// 否则模型里的文案只能是硬编码中文。命名空间保持 <c>LinqCode.Arc.Localization</c>，
/// 视图层的几十处 <c>using</c> 就不用跟着动。
/// </remarks>
public static class ArcLocalizationHub
{
    public static ILocalizer? Current { get; set; }
}
