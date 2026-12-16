using System.Globalization;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Results;
using LinqCode.Localization;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>分页文案必须跟随当前语言，不能在英文界面里显示硬编码的「行」。</summary>
[Collection("ArcLocalizationHub")]
public sealed class GridPagerLocalizationTests
{
    [Fact]
    public void PagerTextUsesActiveLanguageInsteadOfHardcodedChinese()
    {
        var previous = ArcLocalizationHub.Current;
        try
        {
            ArcLocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));
            var pager = new GridPager();

            pager.Load(ResultDoubles.NumberedGrid(1200));
            Assert.Equal("500 of 1200 rows", pager.RowsText);
            Assert.Equal("1–500 of 1200", pager.PageText);

            pager.Load(ResultDoubles.NumberedGrid(40));
            Assert.Equal("40 rows", pager.RowsText);
            Assert.Equal("1–40 of 40", pager.PageText);
        }
        finally
        {
            ArcLocalizationHub.Current = previous;
        }
    }
}

[CollectionDefinition("ArcLocalizationHub", DisableParallelization = true)]
public sealed class ArcLocalizationHubDefinition;
