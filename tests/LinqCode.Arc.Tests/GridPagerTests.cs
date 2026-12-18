using LinqCode.Arc.Services.Results;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 结果表格的分页 / 排序 / 复制 / 导出。
/// </summary>
/// <remarks>
/// 这些是「用户看得见、错了就明显」的行为，而且全在服务层：
/// 分页点一旦挪到界面，复制/导出就会和表格里的行对不上，所以先在这里钉住。
/// </remarks>
public sealed class GridPagerTests
{
    [Fact]
    public void LoadShowsFirstPageAndReportsTotals()
    {
        var pager = new GridPager();

        pager.Load(ResultDoubles.NumberedGrid(1200));

        Assert.Equal(1200, pager.TotalRows);
        Assert.Equal(500, pager.PageRows.Count);
        Assert.Equal("1", pager.PageRows[0].Cells[0].Text);
        // 本页行数与总数不同时两边都报，用户才知道还有多少没看到。
        Assert.Equal("500 / 1200 行", pager.RowsText);
        Assert.Equal("第 1-500 / 共 1200 行", pager.PageText);
        Assert.Equal(3, pager.PageCount);
        Assert.False(pager.CanPrevious);
        Assert.True(pager.CanNext);
    }

    [Fact]
    public void NextPageWalksToTheLastPageAndStops()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.NumberedGrid(1200));

        pager.NextPage();
        pager.NextPage();

        Assert.Equal(2, pager.PageIndex);
        Assert.Equal(200, pager.PageRows.Count);
        Assert.Equal("第 1001-1200 / 共 1200 行", pager.PageText);
        Assert.False(pager.CanNext);
        Assert.True(pager.CanPrevious);

        // 已经在最后一页：再点不能越界（命令的 CanExecute 之外再兜一层）。
        pager.NextPage();
        Assert.Equal(2, pager.PageIndex);
    }

    [Fact]
    public void EverythingFitsInOnePageSoOnlyOneNumberIsShown()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.NumberedGrid(40));

        Assert.Equal("40 行", pager.RowsText);
        Assert.Equal("第 1-40 / 共 40 行", pager.PageText);
        Assert.False(pager.CanNext);
    }

    [Fact]
    public void EmptyGridKeepsPagingBarBlank()
    {
        var pager = new GridPager();

        // 还没有结果：分页条不能显示「第 1-0 行」这种。
        Assert.Equal(string.Empty, pager.PageText);
        Assert.Empty(pager.PageRows);
        Assert.Equal(1, pager.PageCount);

        pager.Load(null);
        Assert.Equal(string.Empty, pager.PageText);
        Assert.Equal(string.Empty, pager.ToTsv());
        Assert.Equal(string.Empty, pager.ToCsv());
    }

    [Fact]
    public void SortComparesNumbersAsNumbersAndTogglesDirection()
    {
        var pager = new GridPager();
        // 全是字符串（功能层已经格式化过），按文本比会把 100 排到 9 前面。
        pager.Load(ResultDoubles.Grid(["值"], ["9"], ["100"], ["20"]));

        pager.SortBy(0);
        Assert.Equal(new[] { "9", "20", "100" }, Texts(pager));
        Assert.Equal(0, pager.SortColumn);
        Assert.False(pager.SortDescending);

        pager.SortBy(0);
        Assert.Equal(new[] { "100", "20", "9" }, Texts(pager));
        Assert.True(pager.SortDescending);
    }

    [Fact]
    public void MixedNumericAndTextColumnSortsWithoutAComparerCycle()
    {
        var pager = new GridPager();
        // 旧比较器里 9<10（数值）、10<1a（字符串）、1a<9（字符串）首尾相接成环：
        // 排序结果随比较顺序漂移，甚至让 List.Sort 抛「比较器不一致」。
        // 整列不全为数值时统一按文本比（ordinal 忽略大小写），全序且可预期。
        pager.Load(ResultDoubles.Grid(["值"], ["9"], ["10"], ["1a"]));

        pager.SortBy(0);
        Assert.Equal(new[] { "10", "1a", "9" }, Texts(pager));

        pager.SortBy(0);
        Assert.Equal(new[] { "9", "1a", "10" }, Texts(pager));
    }

    [Fact]
    public void NonFiniteNumbersFallBackToTextComparison()
    {
        var pager = new GridPager();
        // NaN/Infinity 能被 double.TryParse 读进去，但不是可比较大小的数值；
        // 留在数值分支里 NaN 会永远排最前，与文本列混排也破坏全序。
        pager.Load(ResultDoubles.Grid(["值"], ["NaN"], ["5"], ["2"]));

        pager.SortBy(0);

        Assert.Equal(new[] { "2", "5", "NaN" }, Texts(pager));
    }

    [Fact]
    public void EmptyCellsStayFirstInANumericColumn()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.Grid(["值"], ["10"], [""], ["2"]));

        pager.SortBy(0);
        Assert.Equal(new[] { "", "2", "10" }, Texts(pager));

        pager.SortBy(0);
        Assert.Equal(new[] { "10", "2", "" }, Texts(pager));
    }

    [Fact]
    public void SortingAnotherColumnStartsAscendingAndGoesBackToFirstPage()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.Grid(["A", "B"], ["3", "x"], ["1", "y"], ["2", "z"]));

        pager.SortBy(0);
        pager.NextPage();

        pager.SortBy(1);

        Assert.Equal(1, pager.SortColumn);
        Assert.False(pager.SortDescending);
        Assert.Equal(0, pager.PageIndex);
        Assert.Equal(new[] { "x", "y", "z" }, Texts(pager, 1));
    }

    [Fact]
    public void LoadingAnotherGridResetsPagesAndSort()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.NumberedGrid(1200));
        pager.SortBy(0);
        pager.NextPage();

        pager.Load(ResultDoubles.NumberedGrid(10));

        // 沿用旧页码会落到空页上，所以换表必须复位。
        Assert.Equal(0, pager.PageIndex);
        Assert.Null(pager.SortColumn);
        Assert.Equal("10 行", pager.RowsText);
    }

    [Fact]
    public void TsvKeepsOneRowPerLineAndFlattensTabsInsideCells()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.Grid(["A", "B"], ["含\t制表符", "两\n行"]));

        var lines = pager.ToTsv().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.Equal("A\tB", lines[0]);
        // 单元格里的制表符/换行会被换成空格：留着会把一列拆成两列。
        Assert.Equal("含 制表符\t两 行", lines[1]);
    }

    [Fact]
    public void TsvCopiesOnlySelectedRowsWhenGivenThem()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.Grid(["值"], ["1"], ["2"], ["3"]));

        var text = pager.ToTsv([pager.PageRows[2]]);

        var lines = text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("3", lines[1]);
    }

    [Fact]
    public void CsvQuotesCommasAndDoublesQuotes()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.Grid(["说\"明"], ["含,逗号"], ["含\"引号"]));

        var lines = pager.ToCsv().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // RFC 4180：含逗号/引号/换行的字段必须整段加引号，内部引号写两遍。
        Assert.Equal("\"说\"\"明\"", lines[0]);
        Assert.Equal("\"含,逗号\"", lines[1]);
        Assert.Equal("\"含\"\"引号\"", lines[2]);
    }

    [Fact]
    public void PageSizeChangeGoesBackToFirstPageAndRepaginates()
    {
        var pager = new GridPager();
        pager.Load(ResultDoubles.NumberedGrid(1200));
        pager.NextPage();

        pager.PageSize = 100;

        Assert.Equal(0, pager.PageIndex);
        Assert.Equal(12, pager.PageCount);
        Assert.Equal("第 1-100 / 共 1200 行", pager.PageText);
    }

    [Fact]
    public void CsvKeepsNullCellsEmptyWhileTheGridShowsNull()
    {
        var pager = new GridPager();
        pager.Load(new GridResult(
            "表格",
            [new GridColumn("A", 80), new GridColumn("B", 80)],
            [new GridRow([new GridCell(null, 80), new GridCell("x", 80)])]));

        // 看的时候是 null（与 LINQPad / WPF 网格一致），导出时必须留空：
        // 把显示文本当数据写进 CSV，等于给 NULL 编了一个叫 "null" 的字符串值。
        Assert.Equal("null", pager.PageRows[0].Cells[0].Text);
        var lines = pager.ToCsv().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(",x", lines[1]);
    }

    [Fact]
    public void TruncatedGridMarksRowCountsWithPlus()
    {
        var pager = new GridPager();
        pager.Load(new GridResult(
            "表格",
            [new GridColumn("序号", 80)],
            [.. ResultDoubles.NumberRows(1200).Select(cells => new GridRow([new GridCell(cells[0], 80)]))],
            totalRows: null,
            hasMore: true));

        // 载荷被上限截断（TotalRows 为 null）时，行数不能报成「就这么长」。
        Assert.Equal("500 / 1200+ 行", pager.RowsText);
        Assert.Equal("第 1-500 / 共 1200+ 行", pager.PageText);
    }

    private static string[] Texts(GridPager pager, int column = 0) =>
        [.. pager.PageRows.Select(row => row.Cells[column].Text)];
}
