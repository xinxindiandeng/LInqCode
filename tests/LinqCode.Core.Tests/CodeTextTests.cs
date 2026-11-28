using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

public sealed class CodeTextTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("await Task.Delay(1);", true)]
    [InlineData("var x = await GetAsync();", true)]
    [InlineData("awaitable();", false)]
    [InlineData("xawait", false)]
    [InlineData("awaitawait", false)]
    [InlineData("await await", true)]
    [InlineData("中await", false)]
    [InlineData("await中", false)]
    public void ContainsAwaitRequiresWholeIdentifier(string? code, bool expected) =>
        Assert.Equal(expected, CodeText.ContainsAwait(code));

    [Theory]
    [InlineData("public class Widget { }", true)]
    [InlineData("  static void Main() { }", true)]
    [InlineData("record Point(int X);", true)]
    [InlineData("namespace Demo;", true)]
    [InlineData("publicity();", false)]
    [InlineData("Myclass();", false)]
    [InlineData("var x = 1;", false)]
    [InlineData("// public class Widget", false)]
    [InlineData("class名", false)]
    public void ContainsMemberDeclarationChecksLineStart(string code, bool expected) =>
        Assert.Equal(expected, CodeText.ContainsMemberDeclaration(code));
}
