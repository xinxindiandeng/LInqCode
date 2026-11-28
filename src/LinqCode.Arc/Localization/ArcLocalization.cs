using Avalonia.Markup.Xaml;
using LinqCode.Localization;

namespace LinqCode.Arc.Localization;

// 注意：ArcLocalizationHub 已下沉到 LinqCode.Arc.Services（同一命名空间），
// 输出面板等模型层需要取词；这里只保留 XAML 取词扩展。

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
