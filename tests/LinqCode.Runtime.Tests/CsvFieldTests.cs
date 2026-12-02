using System.Text;
using LinqCode.Abstractions.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// CSV 转义：Arc / WPF / CLI 三份实现合并成 <see cref="Csv"/> 后的唯一口径。
/// </summary>
public sealed class CsvFieldTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line1\nline2", "\"line1\nline2\"")]
    [InlineData("line1\r\nline2", "\"line1\r\nline2\"")]
    public void FieldMatchesRfc4180(string? value, string expected) =>
        Assert.Equal(expected, Csv.Field(value));

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("x\ny", "\"x\ny\"")]
    public void AppendFieldProducesSameTextAsField(string value, string expected)
    {
        // 两个入口（拼串 / 直接追加）必须同源，否则导出与复制会写出两种转义。
        var builder = new StringBuilder();
        Csv.AppendField(builder, value);
        Assert.Equal(expected, builder.ToString());
    }

    [Fact]
    public void AppendFieldKeepsExistingContentAndSeparatorContract()
    {
        // AppendField 不写分隔符：调用方自己拼逗号，这一点不能被"顺手优化"掉。
        var builder = new StringBuilder("prefix");
        Csv.AppendField(builder, "a,b");
        Csv.AppendField(builder, "c");
        Assert.Equal("prefix\"a,b\"c", builder.ToString());
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("a\tb", "a b")]
    [InlineData("line1\nline2", "line1 line2")]
    [InlineData("line1\r\nline2", "line1  line2")]
    public void AppendTsvFieldCollapsesLayoutCharacters(string? value, string expected)
    {
        // WPF 与 Arc 的复制表格原先是两份一模一样的私有实现，统一到 Csv 后行为必须逐字一致。
        var builder = new StringBuilder();
        Csv.AppendTsvField(builder, value);
        Assert.Equal(expected, builder.ToString());
    }
}
