using System.Globalization;
using LinqCode.Core.Settings;
using LinqCode.Localization;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 目录里每个键都得能在两种语言里取到词。
/// </summary>
/// <remarks>
/// 这条测试是给 ResGen 兜底的：resx 里加了键、编译产物里却没有（历史上有过静默丢键），
/// 界面会直接把 <c>Settings.Appearance.Theme</c> 这样的键名显示给用户，
/// 而弹窗本身不会报任何错。
/// </remarks>
public sealed class SettingsLocalizationTests
{
    public static TheoryData<string> Catalogs => new() { "zh-Hans", "en" };

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void EverySettingsTextResolvesInBothLanguages(string culture)
    {
        var localizer = Localizer.Create(new CultureInfo(culture));
        var keys = new List<string>();

        foreach (var page in SettingsCatalog.Pages)
        {
            keys.Add(page.TitleKey);
            foreach (var item in page.Items)
            {
                keys.Add(item.LabelKey);
                if (item.HasDescription)
                {
                    keys.Add(item.DescriptionKey!);
                }

                if (item.HasUnit)
                {
                    keys.Add(item.UnitKey!);
                }

                keys.AddRange(item.ChoiceOptions.Select(option => option.LabelKey));
            }
        }

        keys.Add("Settings.Dialog.Title");
        keys.Add("Settings.Dialog.Search");
        keys.Add("Settings.Dialog.Apply");
        keys.Add("Settings.Dialog.Reset");
        keys.Add("Settings.Dialog.RestartBadge");
        keys.Add("Settings.Dialog.RestartNote");
        keys.Add("Settings.Dialog.NoMatch");
        keys.Add("Settings.Dialog.Applied");
        keys.Add("Settings.Dialog.Ok");
        keys.Add(SettingsEditor.InvalidNumber);
        keys.Add(SettingsEditor.InvalidRange);
        keys.Add(SettingsEditor.InvalidHardCancel);

        var missing = keys
            .Distinct(StringComparer.Ordinal)
            .Where(key => string.Equals(localizer[key], key, StringComparison.Ordinal))
            .ToList();

        Assert.Empty(missing);
    }
}
