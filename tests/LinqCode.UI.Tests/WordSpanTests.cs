using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// "鼠标底下是哪个词"：Ctrl+悬停提示靠它决定给哪一段加下划线。
/// </summary>
/// <remarks>
/// 【为什么这些边界值值得单测】鼠标位置来自像素换算，"词的最后一格"与"后面的空白/标点"是三个不同的字符，
/// 而视觉上它们挨在一起。不把三种都钉住，表现会是"有的词悬停有下划线、有的没有"——
/// 这种不一致现场几乎复现不出来。
/// </remarks>
public sealed class WordSpanTests
{
    private const string Code = "var total = numbers.Count; // 总数";

    [Fact]
    public void MiddleOfWordCoversTheWholeIdentifier()
    {
        var span = WordSpan.At(Code, Code.IndexOf("numbers", StringComparison.Ordinal) + 3);

        Assert.Equal("numbers", Segment(Code, span));
    }

    [Fact]
    public void CaretOnTrailingWhitespaceResolvesTheWordToTheLeft()
    {
        // "var" 与空格之间：offset 指向空格，视觉上鼠标还在词尾。
        var offset = Code.IndexOf(' ');
        Assert.Equal("var", Segment(Code, WordSpan.At(Code, offset)));
    }

    [Fact]
    public void PunctuationHasNoWord()
    {
        // 停在 `numbers.Count` 的点上不该退到左边的词——那会画出"指针在点上、下划线在别的词上"的错觉。
        Assert.True(WordSpan.At(Code, Code.IndexOf(".Count", StringComparison.Ordinal)).IsEmpty);
        Assert.True(WordSpan.At("a = b", 2).IsEmpty);
        Assert.True(WordSpan.At("(", 0).IsEmpty);
    }

    [Fact]
    public void KeywordsAreJustWordsToThisScanner()
    {
        // 关键字也带下划线：这里判的是"是不是标识符字符"，不是"有没有定义"（那要问语义服务）。
        Assert.Equal("var", Segment(Code, WordSpan.At(Code, 1)));
    }

    [Fact]
    public void OffsetAtTextEndOrBeyondClampsToTheLastWord()
    {
        const string code = "total";
        Assert.Equal("total", Segment(code, WordSpan.At(code, code.Length)));
        Assert.Equal("total", Segment(code, WordSpan.At(code, code.Length + 99)));
    }

    [Fact]
    public void EmptyTextHasNoWord()
    {
        Assert.True(WordSpan.At(string.Empty, 0).IsEmpty);
        Assert.True(WordSpan.At("   ", 2).IsEmpty);
    }

    [Fact]
    public void ChineseIdentifierIsTreatedAsOneWord()
    {
        const string code = "Console.WriteLine(数量);";
        var span = WordSpan.At(code, code.IndexOf("数量", StringComparison.Ordinal));

        Assert.Equal("数量", Segment(code, span));
    }

    [Fact]
    public void VerbatimIdentifierIncludesTheAtSign()
    {
        const string code = "var @class = 1;";
        var span = WordSpan.At(code, code.IndexOf("class", StringComparison.Ordinal));

        Assert.Equal("@class", Segment(code, span));
    }

    [Fact]
    public void CommentTextIsStillASpanButCallerSuppressesIt()
    {
        // 扫描器本身不管注释——"别在注释里提示"由调用方用 CodeContextScanner 判定。
        var offset = Code.IndexOf("总数", StringComparison.Ordinal);
        Assert.False(WordSpan.At(Code, offset).IsEmpty);
        Assert.True(CodeContextScanner.IsInCommentOrString(Code, offset));
    }

    private static string Segment(string text, SourceRange span) =>
        span.IsEmpty || span.End > text.Length ? string.Empty : text.Substring(span.Start, span.Length);
}
