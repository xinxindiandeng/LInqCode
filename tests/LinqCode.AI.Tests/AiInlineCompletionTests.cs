using LinqCode.AI.InlineEdit;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class AiInlineCompletionTests
{
    [Fact]
    public void WindowClampsOffsetAndKeepsPrefixSuffix()
    {
        var (prefix, suffix) = AiInlineCompletionService.Window("0123456789", 4, 2, 3);

        Assert.Equal("23", prefix);
        Assert.Equal("456", suffix);
    }

    [Fact]
    public void WindowHandlesOutOfRangeOffsets()
    {
        Assert.Equal(("0123456789", string.Empty), AiInlineCompletionService.Window("0123456789", 99, 100, 100));
        Assert.Equal((string.Empty, "0123456789"), AiInlineCompletionService.Window("0123456789", -5, 100, 100));
    }

    [Fact]
    public void NormalizeStripsMarkdownFence()
    {
        Assert.Equal(
            "Console.WriteLine(1);",
            AiInlineCompletionService.Normalize("```csharp\nConsole.WriteLine(1);\n```"));
    }

    [Fact]
    public void NormalizeReturnsNullForEmptyOrFenceOnly()
    {
        Assert.Null(AiInlineCompletionService.Normalize(null));
        Assert.Null(AiInlineCompletionService.Normalize("   \n"));
        Assert.Null(AiInlineCompletionService.Normalize("```\n```"));
    }
}
