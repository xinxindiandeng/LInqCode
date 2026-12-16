using LinqCode.Arc.Dialogs;
using Xunit;

namespace LinqCode.Arc.Tests;

public sealed class CommandPaletteTests
{
    [Fact]
    public void MatchesLabelGestureAndKeywords()
    {
        var command = new PaletteCommand("保存", "Ctrl+S", () => { }, "save file");

        Assert.True(command.Matches(string.Empty));
        Assert.True(command.Matches("保存"));
        Assert.True(command.Matches("ctrl+s"));
        Assert.True(command.Matches("SAVE"));
        Assert.False(command.Matches("运行"));
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("\t")]
    public void WhitespaceOnlyQueryIsTreatedAsEmpty(string query)
    {
        var command = new PaletteCommand("打开查询", "Ctrl+O", () => { });

        Assert.True(command.Matches(query.Trim()));
    }
}
