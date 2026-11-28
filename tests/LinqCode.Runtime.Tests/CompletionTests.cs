using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Semantic;
using LinqCode.Runtime.Semantic.Completion;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>补全的上下文判定、重载合并、关键字/片段提供与抑制规则。</summary>
public sealed class CompletionTests
{
    private static readonly CompileOptions Options = new() { QueryDirectory = Path.GetTempPath() };

    /// <summary>把 <c>|</c> 当插入符，去掉后返回代码与偏移。</summary>
    private static (DocumentSnapshot Snapshot, int Caret) At(string codeWithCaret)
    {
        var caret = codeWithCaret.IndexOf('|');
        Assert.True(caret >= 0, "测试用例必须用 | 标出插入符");
        var code = codeWithCaret.Remove(caret, 1);
        return (DocumentSnapshot.FromCode(code, Options), caret);
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string codeWithCaret)
    {
        var (snapshot, caret) = At(codeWithCaret);
        return await new RoslynSemanticService().GetCompletionsAsync(snapshot, caret, CancellationToken.None);
    }

    [Fact]
    public async Task MemberCompletionInsertsParenthesesAndKeepsCaretInside()
    {
        var items = await CompleteAsync("\"hello\".ToU|");

        var upper = Assert.Single(items, item => item.DisplayText == "ToUpper");
        Assert.Equal("Method", upper.Kind);
        Assert.Equal("ToUpper()", upper.InsertText);
        Assert.Equal("ToUpper(".Length, upper.CaretOffset);
        Assert.Equal("\"hello\".".Length, upper.ReplacementStart);
        Assert.Equal(3, upper.ReplacementLength);
        Assert.Equal("string", upper.TypeHint);
        Assert.Contains("string.ToUpper()", upper.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OverloadsCollapseIntoOneItemWithCount()
    {
        var items = await CompleteAsync("Console.Wri|");

        var writeLine = Assert.Single(items, item => item.DisplayText == "WriteLine");
        Assert.True(writeLine.OverloadCount > 1, $"重载应合并，实际 {writeLine.OverloadCount}");
        Assert.Equal("void", writeLine.TypeHint);
    }

    [Fact]
    public async Task GenericMethodSkipsParentheses()
    {
        var items = await CompleteAsync("Array.Emp|");

        var empty = Assert.Single(items, item => item.DisplayText == "Empty");
        Assert.Equal("Empty", empty.InsertText);
        Assert.Equal(empty.InsertText.Length, empty.CaretOffset);
    }

    [Fact]
    public async Task DeclaredMembersSortBeforeInherited()
    {
        var items = await CompleteAsync("Console.Wri|");

        var names = items.Select(item => item.DisplayText).ToList();
        Assert.Contains("WriteLine", names);

        // Console 自己声明的成员（Write*）应排在继承来的 ToString/Equals 之前。
        var writeIndex = names.IndexOf("WriteLine");
        var toStringIndex = names.IndexOf("ToString");
        Assert.True(toStringIndex < 0 || writeIndex < toStringIndex, "继承成员应排在声明成员之后");
    }

    [Fact]
    public async Task TypePositionOnlyOffersTypes()
    {
        var items = await CompleteAsync("var value = new Conso|");

        Assert.Contains(items, item => item.DisplayText == "Console" && item.Kind == "Class");
        Assert.DoesNotContain(items, item => item.Kind is "Method" or "Property" or "Local");
    }

    [Fact]
    public async Task TypeKeywordsAvailableInTypePosition()
    {
        // 局部声明位置：str 作为类型名是合法的标识符，前缀 "str" 应命中类型关键字 string。
        var items = await CompleteAsync("str| value = null;");

        Assert.Contains(items, item => item.DisplayText == "string" && item.Kind == "Keyword");
        Assert.DoesNotContain(items, item => item.DisplayText == "await");
    }

    [Fact]
    public async Task UnknownReceiverYieldsNothing()
    {
        var items = await CompleteAsync("unknown.Receiver.|");

        Assert.Empty(items);
    }

    [Fact]
    public async Task CommentAndStringSuppressCompletion()
    {
        Assert.Empty(await CompleteAsync("// Conso|"));
        Assert.Empty(await CompleteAsync("var text = \"Conso|\";"));
        Assert.Empty(await CompleteAsync("/* Conso| */"));
    }

    [Fact]
    public async Task InterpolatedStringHoleStillCompletes()
    {
        var items = await CompleteAsync("var text = $\"{Conso|\";");

        Assert.Contains(items, item => item.DisplayText == "Console");
    }

    [Fact]
    public async Task QualifiedNameReceiverCompletes()
    {
        var items = await CompleteAsync("System.Cons|");

        Assert.Contains(items, item => item.DisplayText == "Console" && item.Kind == "Class");
    }

    [Fact]
    public async Task AttributeCompletionTrimsSuffix()
    {
        // 局部函数上的特性：`[Obso]` 单独写会被当成集合表达式，必须给它一个真的特性宿主。
        var items = await CompleteAsync("[Obso|]\nvoid Local() { }");

        var obsolete = Assert.Single(items, item => item.DisplayText == "Obsolete");
        Assert.Equal("Obsolete", obsolete.InsertText);
        Assert.Equal("Class", obsolete.Kind);
        Assert.Contains("ObsoleteAttribute", obsolete.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DirectiveCompletionOffersPreprocessorKeywords()
    {
        var items = await CompleteAsync("#i|");

        Assert.Contains(items, item => item.DisplayText == "if");
        Assert.DoesNotContain(items, item => item.Kind == "Class");
    }

    [Fact]
    public async Task ExpressionPositionMixesKeywordsAndSnippets()
    {
        var items = await CompleteAsync("cw|");

        var snippet = Assert.Single(items, item => item.Source == "Snippet");
        Assert.Equal("cw", snippet.DisplayText);
        Assert.Equal("Console.WriteLine();", snippet.InsertText);
        Assert.Equal("Console.WriteLine(".Length, snippet.CaretOffset);
    }

    [Fact]
    public async Task SnippetNeverShadowsKeyword()
    {
        var items = await CompleteAsync("prop|");

        Assert.Single(items, item => item.DisplayText == "prop");
        Assert.Equal("Snippet", items.Single(item => item.DisplayText == "prop").Source);
    }

    [Fact]
    public async Task PrefixMatchRanksBeforeSubstringMatch()
    {
        // "ine" 命中 WriteLine（词中）与 LineCount? 用一个可控例子：Console.In 前缀命中 In/Invalidate。
        var items = await CompleteAsync("Console.In|");

        var prefixMatches = items.TakeWhile(item => item.Rank <= CompletionMatcher.RankPrefix).Count();
        Assert.True(prefixMatches > 0, "至少应有一条前缀命中排在前面");
        Assert.All(
            items.Take(prefixMatches),
            item => Assert.StartsWith("In", item.DisplayText, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MatcherPrefersWordStartOverInnerSubstring()
    {
        Assert.True(CompletionMatcher.TryMatch("WriteLine", "Line", out var wordStart, out var wordIndex));
        Assert.Equal(CompletionMatcher.RankWordStart, wordStart);
        Assert.Equal(5, wordIndex);

        Assert.True(CompletionMatcher.TryMatch("WriteLine", "rite", out var inner, out var innerIndex));
        Assert.Equal(CompletionMatcher.RankSubstring, inner);
        Assert.Equal(1, innerIndex);

        Assert.False(CompletionMatcher.TryMatch("WriteLine", "wln", out _, out _));
    }
}
