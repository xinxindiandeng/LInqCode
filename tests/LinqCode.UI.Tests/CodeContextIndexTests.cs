using ICSharpCode.AvalonEdit.Document;
using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class CodeContextIndexTests
{
    [Fact]
    public void CachedIndexMatchesLineByLineScanner()
    {
        const string Code = "var x = 1;\n// comment\nvar s = \"text\";\n/* block\nend */ var y = 2;\n";
        var index = new CodeContextIndex(new TextDocument(Code));

        for (var offset = 0; offset <= Code.Length; offset++)
        {
            Assert.Equal(
                CodeContextScanner.IsInCommentOrString(Code, offset),
                index.IsInCommentOrString(offset));
        }
    }

    [Fact]
    public void CheckpointsAreInvalidatedAfterEdit()
    {
        var document = new TextDocument("var a = 1;\nvar b = 2;");
        var index = new CodeContextIndex(document);
        Assert.False(index.IsInCommentOrString(document.TextLength - 1));

        document.Insert(0, "/* ");
        document.Insert(document.TextLength, " */");

        Assert.True(index.IsInCommentOrString(document.TextLength - 2));
    }

    [Fact]
    public void ClosingBlockCommentRestoresCodeState()
    {
        var document = new TextDocument("/* one\ntwo */\nvar a = 1;");
        var index = new CodeContextIndex(document);

        var commentOffset = document.Text.IndexOf("two", StringComparison.Ordinal);
        var codeOffset = document.Text.IndexOf("var a", StringComparison.Ordinal);

        Assert.True(index.IsInCommentOrString(commentOffset));
        Assert.False(index.IsInCommentOrString(codeOffset));
        Assert.False(index.IsInCommentOrString(document.TextLength));
    }
}
