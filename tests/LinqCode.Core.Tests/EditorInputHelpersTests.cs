using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>编辑器细粒度辅助逻辑：自动括号决策与缩进参考线计算。</summary>
public sealed class EditorInputHelpersTests
{
    [Fact]
    public void OpeningBracketInsertsPairingClosing()
    {
        var action = AutoClosingBrackets.Decide("var x = ", 8, "(", out var closing);

        Assert.Equal(AutoCloseAction.InsertClosing, action);
        Assert.Equal(')', closing);
    }

    [Fact]
    public void OpeningBracketSkipsWhenFollowedByIdentifier()
    {
        var action = AutoClosingBrackets.Decide("foo", 0, "(", out var closing);

        Assert.Equal(AutoCloseAction.None, action);
        Assert.Equal('\0', closing);
    }

    [Fact]
    public void ClosingBracketSkipsOverExistingOne()
    {
        var action = AutoClosingBrackets.Decide("()", 1, ")", out var closing);

        Assert.Equal(AutoCloseAction.SkipOver, action);
        Assert.Equal(')', closing);
    }

    [Fact]
    public void OpeningBracketInEmptyDocumentStillCloses()
    {
        // 空文档里打第一个括号也要补全：不能因为「没有上下文」就退化成不处理。
        Assert.Equal(AutoCloseAction.InsertClosing, AutoClosingBrackets.Decide("", 0, "(", out var closing));
        Assert.Equal(')', closing);
    }

    [Fact]
    public void MultiCharacterInputIsLeftToEditor()
    {
        Assert.Equal(AutoCloseAction.None, AutoClosingBrackets.Decide("", 0, "()", out _));
    }

    [Fact]
    public void IndentGuidesFollowTabSizeAndIgnoreBlankLines()
    {
        Assert.Equal([5], IndentGuideCalculator.Compute("    foo", 4));
        Assert.Equal([5, 9], IndentGuideCalculator.Compute("        foo", 4));
        Assert.Empty(IndentGuideCalculator.Compute("    ", 4));
        Assert.Empty(IndentGuideCalculator.Compute("foo", 4));
    }

    [Fact]
    public void IndentGuidesExpandTabsToNextStop()
    {
        // \t 展开到 4 个空格，参考线落在制表符之后的列（1 基第 2 列）。
        Assert.Equal([2], IndentGuideCalculator.Compute("\tfoo", 4));
    }

    [Fact]
    public void ZeroAllocationOverloadMatchesTheStringVersion()
    {
        // 渲染热路径走的是 span 版本（每帧每行都调，不能分配）：两版结果必须一模一样，
        // 否则「看起来一样、实际少画一条线」这种差异只会在滚动时露出来。
        Span<int> buffer = stackalloc int[IndentGuideCalculator.MaxGuides];
        foreach (var line in new[] { "    foo", "        foo", "\tfoo", "  \t  foo", "foo", "    " })
        {
            var indent = line.AsSpan(0, line.Length - line.TrimStart(' ', '\t').Length);
            var hasContent = indent.Length < line.Length;

            var count = IndentGuideCalculator.ComputeIndent(4, indent, hasContent, buffer);

            Assert.Equal(IndentGuideCalculator.Compute(line, 4), buffer[..count].ToArray());
        }
    }

    [Fact]
    public void ZeroAllocationOverloadStopsAtMaxGuides()
    {
        // 缓冲区比参考线条数小时只写满为止：不能让调用方越界，也不该为此抛异常。
        Span<int> buffer = stackalloc int[2];
        var count = IndentGuideCalculator.ComputeIndent(1, new string(' ', 8), lineHasContent: true, buffer);

        Assert.Equal(2, count);
        Assert.Equal([2, 3], buffer.ToArray());
    }
}
