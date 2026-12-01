using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class EditorTextOperationsTests
{
    [Fact]
    public void ToggleCommentAddsPrefixAfterIndentation()
    {
        const string text = "    var a = 1;\nvar b = 2;";

        var result = EditorTextOperations.ToggleComment(text, 0, 0);

        Assert.Equal("    // var a = 1;\nvar b = 2;", result.Text);
        Assert.Equal("    // var a = 1;", result.Text.Substring(result.SelectionStart, result.SelectionLength));
    }

    [Fact]
    public void ToggleCommentRemovesPrefixFromEveryCommentedLine()
    {
        const string text = "    // a\n    //b";

        var result = EditorTextOperations.ToggleComment(text, 0, text.Length);

        Assert.Equal("    a\n    b", result.Text);
        Assert.Equal(0, result.SelectionStart);
        Assert.Equal(result.Text.Length, result.SelectionLength);
    }

    [Fact]
    public void ToggleCommentCommentsMixedSelectionAndSkipsBlankLines()
    {
        const string text = "a\n\nb";

        var result = EditorTextOperations.ToggleComment(text, 0, text.Length);

        Assert.Equal("// a\n\n// b", result.Text);
    }

    [Fact]
    public void SetCommentOnlyTouchesLinesThatNeedChanging()
    {
        const string text = "// a\nb";

        Assert.Equal("// a\n// b", EditorTextOperations.SetComment(text, 0, text.Length, comment: true).Text);
        Assert.Equal("a\nb", EditorTextOperations.SetComment(text, 0, text.Length, comment: false).Text);
    }

    [Fact]
    public void BracifyWrapsSelectedLinesAndKeepsIndentation()
    {
        const string text = "    a;\n    b;";

        var result = EditorTextOperations.Bracify(text, 0, text.Length);

        Assert.Equal("    {\n        a;\n        b;\n    }", result.Text);
        Assert.Equal("        a;\n        b;", result.Text.Substring(result.SelectionStart, result.SelectionLength));
    }

    [Fact]
    public void BracifyWorksOnCaretLineWhenNothingIsSelected()
    {
        const string text = "x;\ny;";

        var result = EditorTextOperations.Bracify(text, 3, 0);

        Assert.Equal("x;\n{\n    y;\n}", result.Text);
    }

    [Fact]
    public void DuplicateLinesInsertsCopyBelowAndKeepsNewLineStyle()
    {
        const string text = "a\r\nb\r\nc";

        var result = EditorTextOperations.DuplicateLines(text, 3, 0);

        Assert.Equal("a\r\nb\r\nb\r\nc", result.Text);
        Assert.Equal(6, result.SelectionStart);
    }

    [Fact]
    public void MoveLinesUpSwapsWithPreviousLine()
    {
        const string text = "a\nb\nc";

        var result = EditorTextOperations.MoveLines(text, 2, 0, -1);

        Assert.Equal("b\na\nc", result.Text);
        Assert.Equal("b", result.Text.Substring(result.SelectionStart, result.SelectionLength));
    }

    [Fact]
    public void MoveLinesDownSwapsWithNextLine()
    {
        const string text = "a\nb\nc";

        var result = EditorTextOperations.MoveLines(text, 0, 0, 1);

        Assert.Equal("b\na\nc", result.Text);
        Assert.Equal(2, result.SelectionStart);
    }

    [Fact]
    public void MoveLinesAtBoundariesLeavesTextUntouched()
    {
        const string text = "a\nb";

        Assert.Equal(text, EditorTextOperations.MoveLines(text, 0, 0, -1).Text);
        Assert.Equal(text, EditorTextOperations.MoveLines(text, 2, 0, 1).Text);
    }
}
