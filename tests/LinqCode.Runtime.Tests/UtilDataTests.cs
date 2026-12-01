using System.Data;
using System.Globalization;
using LINQPad;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// <c>Util</c> 数据族（CSV / Expando / Try / ToHtmlString / 排版）的契约：
/// 输出形态、列序、文化、转义，以及「哪些输入必须被拒绝」。
/// </summary>
public sealed class UtilDataTests
{
    private sealed record Order(int Id, string Name, decimal Amount);

    [Fact]
    public void CsvHasHeaderThenOneLinePerRow()
    {
        var csv = Util.ToCsvString(new[]
        {
            new Order(1, "北岸书店", 12.5m),
            new Order(2, "南岸书店", 3m),
        });

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("Id,Name,Amount", lines[0]);
        Assert.Equal("1,北岸书店,12.5", lines[1]);
        Assert.Equal("2,南岸书店,3", lines[2]);
    }

    [Fact]
    public void CsvQuotesFieldsContainingSeparatorsQuotesOrNewlines()
    {
        var csv = Util.ToCsvString(new[]
        {
            new Order(1, "a,b", 1m),
            new Order(2, "say \"hi\"", 2m),
            new Order(3, "两行\n文本", 3m),
        });

        Assert.Contains("\"a,b\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"say \"\"hi\"\"\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"两行\n文本\"", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void CsvHonoursRequestedColumnOrder()
    {
        var csv = Util.ToCsvString([new Order(7, "北岸", 1m)], ["Name", "Id"]);

        Assert.Equal("Name,Id\r\n北岸,7\r\n", csv);
    }

    [Fact]
    public void CsvCanUseInvariantCultureForNumbers()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            // 德语区小数点用逗号：不指定固定文化时，一行会被拆成两列 —— 这正是要避免的事。
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var current = Util.ToCsvString([new Order(1, "a", 1.5m)]);
            var invariant = Util.ToCsvString([new Order(1, "a", 1.5m)], useInvariantCulture: true, membersToInclude: null);

            Assert.Contains("1,5", current, StringComparison.Ordinal);
            Assert.Contains("1.5", invariant, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void CsvOfEmptySequenceIsEmpty()
    {
        Assert.Equal(string.Empty, Util.ToCsvString(Array.Empty<Order>()));
        Assert.Equal(string.Empty, Util.ToCsvString(new[] { 1, 2, 3 }));
    }

    [Fact]
    public void CsvExportsDataTableIncludingColumnFilter()
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "北岸");
        table.Rows.Add(2, "南岸");

        Assert.Equal("Id,Name\r\n1,北岸\r\n2,南岸\r\n", Util.ToCsvString(table));
        Assert.Equal("Name\r\n北岸\r\n南岸\r\n", Util.ToCsvString(table, ["Name"]));
    }

    [Fact]
    public void WriteCsvWritesTheSameTextItWouldReturn()
    {
        var path = Path.Combine(Path.GetTempPath(), "linqcode-csv-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            Util.WriteCsv([new Order(1, "北岸", 9m)], path);

            Assert.Equal(Util.ToCsvString([new Order(1, "北岸", 9m)]), File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ExpandoFlattensPropertiesAndFiltersByName()
    {
        var order = new Order(3, "北岸", 1m);

        var all = (IDictionary<string, object?>)Util.ToExpando(order);
        Assert.Equal(new[] { "Id", "Name", "Amount" }, all.Keys.ToArray());

        var onlyName = (IDictionary<string, object?>)Util.ToExpando(order, include: "Name");
        Assert.Equal(new[] { "Name" }, onlyName.Keys.ToArray());

        var withoutAmount = (IDictionary<string, object?>)Util.ToExpando(order, exclude: "*Amount");
        Assert.Equal(new[] { "Id", "Name" }, withoutAmount.Keys.ToArray());
    }

    [Fact]
    public void ExpandoCopiesDictionariesInsteadOfReflectingThem()
    {
        // 反射 ExpandoObject 得到的是 Count / Keys / Values，用户要的数据一个都不在。
        var source = new Dictionary<string, object?> { ["A"] = 1, ["B"] = 2 };

        var result = (IDictionary<string, object?>)Util.ToExpando(source, nameOrder: true);

        Assert.Equal(new[] { "A", "B" }, result.Keys.ToArray());
        Assert.Equal(1, result["A"]);
    }

    [Fact]
    public void TryReturnsFallbackInsteadOfThrowing()
    {
        Assert.Equal(-1, Util.Try(() => int.Parse("abc"), -1));
        Assert.Equal(42, Util.Try(() => int.Parse("42"), -1));
        Assert.Equal("bad", Util.Try(
            () => throw new InvalidOperationException("bad"),
            ex => ex.Message));
    }

    [Fact]
    public void TryActionReportsTheExceptionItCaught()
    {
        Assert.Null(Util.Try(() => { }));
        var error = Util.Try(() => throw new InvalidOperationException("炸了"));
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void ToHtmlStringProducesStandaloneDocumentUnlessNoHeader()
    {
        var full = Util.ToHtmlString(new Order(1, "北岸", 2m));
        Assert.StartsWith("<!DOCTYPE html>", full, StringComparison.Ordinal);
        Assert.Contains("lp-dump", full, StringComparison.Ordinal);
        Assert.Contains("北岸", full, StringComparison.Ordinal);

        var fragment = Util.ToHtmlString(enableExpansions: false, noHeader: true, new Order(1, "北岸", 2m));
        Assert.DoesNotContain("<!DOCTYPE", fragment, StringComparison.Ordinal);
        Assert.StartsWith("<div class=\"lp-dump\">", fragment, StringComparison.Ordinal);
    }

    [Fact]
    public void ToHtmlStringEscapesScriptInjectedValues()
    {
        var html = Util.ToHtmlString(enableExpansions: false, noHeader: false, "<script>alert(1)</script>");

        Assert.DoesNotContain("<script>alert(1)</script>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
    }

    [Fact]
    public void WordRunGapsOnlyWhenAsked()
    {
        var withGaps = Util.WordRun(true, "甲", "乙").ToHtml();
        var tight = Util.WordRun(false, "甲", "乙").ToHtml();

        Assert.Contains("甲", withGaps, StringComparison.Ordinal);
        Assert.Contains("lp-gap", withGaps, StringComparison.Ordinal);
        Assert.DoesNotContain("lp-gap", tight, StringComparison.Ordinal);
    }

    [Fact]
    public void FixedFontCarriesMonospaceAndOptionalColour()
    {
        var html = Util.FixedFont("SELECT 1", "#c00", "12px").ToHtml();

        Assert.Contains("monospace", html, StringComparison.Ordinal);
        Assert.Contains("SELECT 1", html, StringComparison.Ordinal);
        Assert.Contains("#c00", html, StringComparison.Ordinal);
    }

    [Fact]
    public void MergeConcatenatesWithoutSeparators()
    {
        var html = Util.Merge("甲", 2).ToHtml();

        Assert.Contains("甲", html, StringComparison.Ordinal);
        Assert.Contains("2", html, StringComparison.Ordinal);
        Assert.DoesNotContain("lp-gap", html, StringComparison.Ordinal);
    }
}
