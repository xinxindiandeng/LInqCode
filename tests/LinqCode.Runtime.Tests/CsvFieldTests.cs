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
}
