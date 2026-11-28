using LinqCode.Core.Settings;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>设置目录的完整性约束：条目进目录就得能编辑、能校验、能重置。</summary>
public sealed class SettingsCatalogTests
{
    [Fact]
    public void EveryItemHasUniqueNonEmptyKey()
    {
        var keys = SettingsCatalog.AllItems.Select(item => item.Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, key => Assert.False(string.IsNullOrWhiteSpace(key)));
    }

    [Fact]
    public void EveryItemDeclaresLabelAndIsReachableByKey()
    {
        foreach (var item in SettingsCatalog.AllItems)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.LabelKey));

            // 目录之外的 key 一律当作「已下线」：Find 必须能把它找回来，否则重置/校验会静默失效。
            Assert.Same(item, SettingsCatalog.Find(item.Key));
        }
    }

    [Fact]
    public void ChoiceItemsDeclareOptionsAndDefaultIsOneOfThem()
    {
        var choices = SettingsCatalog.AllItems.Where(item => item.Kind == SettingKind.Choice).ToList();

        Assert.NotEmpty(choices);
        foreach (var item in choices)
        {
            Assert.True(item.ChoiceOptions.Count >= 2, $"{item.Key} 至少要两个选项");
            Assert.Contains(
                item.ChoiceOptions,
                option => string.Equals(option.Value, item.Default as string, StringComparison.Ordinal));
            Assert.All(item.ChoiceOptions, option => Assert.False(string.IsNullOrWhiteSpace(option.LabelKey)));
        }
    }

    [Fact]
    public void NumberItemsDeclareRangeAndDefaultInsideIt()
    {
        var numbers = SettingsCatalog.AllItems.Where(item => item.Kind == SettingKind.Number).ToList();

        Assert.NotEmpty(numbers);
        foreach (var item in numbers)
        {
            Assert.True(item.Min < item.Max, $"{item.Key} 的区间不成立");
            var value = Assert.IsType<double>(item.Default);
            Assert.InRange(value, item.Min, item.Max);
            Assert.True(item.HasUnit, $"{item.Key} 是数字项，应声明单位");
        }
    }

    [Fact]
    public void ToggleItemsDefaultToBoolean()
    {
        foreach (var item in SettingsCatalog.AllItems.Where(item => item.Kind == SettingKind.Toggle))
        {
            // 默认值写错类型会让「重置」静默变成 false，勾选框初始状态也就跟着错。
            Assert.IsType<bool>(item.Default);
        }
    }

    [Fact]
    public void EditorIndentItemsMatchPersistedDefaults()
    {
        // settings.json 里 EditorSettings.TabSize=4 / UseSpaces=true 是早就存在的字段，
        // 目录默认值必须与之一致：否则用户什么都没改，弹窗里也会显示成「被改过」的值。
        var tab = Assert.IsType<SettingItem>(SettingsCatalog.Find(SettingsCatalog.TabSize));
        Assert.Equal(4d, tab.Default);
        Assert.Equal(1d, tab.Min);
        Assert.Equal(8d, tab.Max);
        Assert.False(tab.RequiresRestart);

        var spaces = Assert.IsType<SettingItem>(SettingsCatalog.Find(SettingsCatalog.UseSpaces));
        Assert.Equal(true, spaces.Default);
        Assert.False(spaces.RequiresRestart);
    }

    [Fact]
    public void CoercePullsOutOfRangeNumbersBackIntoRange()
    {
        var font = SettingsCatalog.Find(SettingsCatalog.FontSize)!;

        Assert.Equal(font.Max, font.Coerce(999d));
        Assert.Equal(font.Min, font.Coerce(-5d));
        Assert.Equal(13d, font.Coerce(13d));
    }

    [Fact]
    public void CoerceFallsBackToFirstOptionForUnknownChoice()
    {
        var theme = SettingsCatalog.Find(SettingsCatalog.Theme)!;

        Assert.Equal("system", theme.Coerce("neon"));
        Assert.Equal("dark", theme.Coerce("dark"));
    }

    [Fact]
    public void FilterDropsPagesTheFrontendDoesNotSupport()
    {
        var supported = new HashSet<string>(StringComparer.Ordinal)
        {
            SettingsCatalog.Theme,
            SettingsCatalog.FontSize,
        };

        var pages = SettingsCatalog.Filter(key => key, isSupported: key => supported.Contains(key));

        var items = pages.SelectMany(page => page.Items).ToList();
        Assert.Equal(2, items.Count);
        Assert.Single(pages);
        Assert.Equal("appearance", pages[0].Id);
    }

    [Fact]
    public void FilterMatchesKeywordsAndToleratesLatinCase()
    {
        var pages = SettingsCatalog.Filter(key => key, search: "FONT");

        var items = pages.SelectMany(page => page.Items).Select(item => item.Key).ToList();
        Assert.Contains(SettingsCatalog.FontSize, items);
    }

    [Fact]
    public void FilterRequiresEveryToken()
    {
        // 两个词都必须命中：只含「取消」的项不该出现在「取消 强制」的结果里。
        var pages = SettingsCatalog.Filter(key => key, search: "取消 强制");

        var items = pages.SelectMany(page => page.Items).Select(item => item.Key).ToList();
        Assert.Equal([SettingsCatalog.HardCancelMs], items);
    }

    [Fact]
    public void FilterKeepsWholePageWhenPageTitleMatches()
    {
        var pages = SettingsCatalog.Filter(
            key => key switch
            {
                "Settings.Page.Editor" => "编辑器",
                _ => string.Empty,
            },
            search: "编辑器");

        Assert.Single(pages);

        // 命中页标题时保留整页：条数取目录真值，加条目时这里会跟着涨（不是写死的业务常量）。
        Assert.Equal(SettingsCatalog.Pages.Single(page => page.Id == "editor").Items.Count(), pages[0].Items.Count());
    }

    [Fact]
    public void FilterReturnsNothingWhenNoItemMatches()
    {
        var pages = SettingsCatalog.Filter(key => key, search: "绝不存在的设置项");

        Assert.Empty(pages);
    }

    [Fact]
    public void TokenizeSplitsOnWhitespaceAndIgnoresEmptyQuery()
    {
        Assert.Empty(SettingsCatalog.Tokenize("   "));
        Assert.Equal(["a", "b"], SettingsCatalog.Tokenize(" a  b "));
    }
}
