using System.Globalization;
using LinqCode.Localization;
using LinqCode.UI.Grid;
using LinqCode.UI.Localization;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class GridViewPagingTests
{
    [Fact]
    public void TruncatedSourceWithoutTotalStillMarksCountsWithPlus()
    {
        var previous = LocalizationHub.Current;
        try
        {
            LocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

            // 流式源不知道总数（null），HasMore 是唯一的截断信号：没有 + 用户会以为就 500 行。
            Assert.Equal("500+ 行", GridView.BuildRowsText(500, total: null, hasMore: true));
            Assert.Equal("第 1–500+ 行", GridView.BuildPageText(0, 500, total: null, hasMore: true));

            Assert.Equal("40 行", GridView.BuildRowsText(40, total: null, hasMore: false));
            Assert.Equal("第 1–40 行", GridView.BuildPageText(0, 40, total: null, hasMore: false));
            Assert.Equal("第 1–40 行，共 1200+ 行", GridView.BuildPageText(0, 40, 1200, hasMore: true));
        }
        finally
        {
            LocalizationHub.Current = previous;
        }
    }

    [Fact]
    public void CsvExportFilterFollowsTheCurrentLanguage()
    {
        var previous = LocalizationHub.Current;
        try
        {
            LocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));
            Assert.Equal("CSV file (*.csv)|*.csv|All files (*.*)|*.*", GridView.BuildCsvFilter());

            LocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));
            Assert.Equal("CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*", GridView.BuildCsvFilter());
        }
        finally
        {
            LocalizationHub.Current = previous;
        }
    }
}
