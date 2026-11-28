using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Core.Tests;

public sealed class QueryDocumentTests
{
    [Fact]
    public void ExpressionWithoutHeaderIsDefault()
    {
        var document = QueryDocument.Parse("1 + 1");

        Assert.False(document.HadHeader);
        Assert.Equal(QueryKind.Expression, document.Header.Kind);
        Assert.Equal("1 + 1", document.Code);
    }

    [Fact]
    public void HeaderKindAndCodeAreParsed()
    {
        const string text = "<Query Kind=\"Statements\">\n  <Name>Test</Name>\n</Query>\n\nvar x = 1;";

        var document = QueryDocument.Parse(text);

        Assert.True(document.HadHeader);
        Assert.Equal(QueryKind.Statements, document.Header.Kind);
        Assert.Equal("Test", document.Header.Name);
        Assert.Contains("var x = 1;", document.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownHeaderElementsArePreserved()
    {
        const string text = "<Query Kind=\"Statements\">\n  <FutureSetting>42</FutureSetting>\n</Query>\n\nint y = 2;";

        var document = QueryDocument.Parse(text);
        var saved = document.ToFileText();

        Assert.Contains("<FutureSetting>42</FutureSetting>", saved, StringComparison.Ordinal);
        Assert.Contains("int y = 2;", saved, StringComparison.Ordinal);
    }
}
