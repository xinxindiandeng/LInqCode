using System.Windows.Markup;
using LinqCode.Localization;

namespace LinqCode.UI.Localization;

/// <summary>XAML 取词：{loc:Loc Key=Menu.File.New}。</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        LocalizationHub.Current?[Key] ?? Key;
}

public static class LocalizationHub
{
    public static ILocalizer? Current { get; set; }
}
