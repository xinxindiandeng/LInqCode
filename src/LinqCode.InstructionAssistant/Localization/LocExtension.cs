using System.Windows.Markup;
using LinqCode.Localization;

namespace LinqCode.InstructionAssistant.Localization;

/// <summary>XAML 取词：{loc:Loc Key=InstructionAssistant.SearchHint}。</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        AppLocalization.Current?[Key] ?? Key;
}

public static class AppLocalization
{
    public static ILocalizer? Current { get; set; }
}
