using LinqCode.Runtime.Inspection;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class IlFormatterTests
{
    [Theory]
    [InlineData("", "\"\"")]
    [InlineData("plain", "\"plain\"")]
    [InlineData("a\\b", "\"a\\\\b\"")]
    [InlineData("a\"b", "\"a\\\"b\"")]
    [InlineData("a\r\n\tb", "\"a\\r\\n\\tb\"")]
    public void QuoteEscapesSpecialCharacters(string input, string expected) =>
        Assert.Equal(expected, IlFormatter.Quote(input));

    [Fact]
    public void QuoteLeavesUnicodeIntact() =>
        Assert.Equal("\"中文\"", IlFormatter.Quote("中文"));
}
