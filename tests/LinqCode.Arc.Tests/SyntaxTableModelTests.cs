using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Output;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 语法页：折叠、搜索、种类过滤与状态行。
/// </summary>
/// <remarks>
/// 折叠不删行、只跳过子树；搜索忽略折叠但要带上祖先链。
/// 这两条都是「看起来一样、实现错一点点就废」的行为，值得逐条钉住。
/// </remarks>
public sealed class SyntaxTableModelTests
{
    [Fact]
    public void LoadShowsWholeTreeExpandedLikeTheReferenceApp()
    {
        var model = new SyntaxTableModel();

        model.Load("a + b", Service());

        Assert.Equal(6, model.Rows.Count);
        Assert.Equal(6, model.TotalRows);
        Assert.False(model.IsEmpty);
        Assert.Equal("显示 6 / 共 6 行", model.Summary);
        // 根节点有子节点，所以带展开器且处于展开态。
        Assert.True(model.Rows[0].HasChildren);
        Assert.True(model.Rows[0].IsExpanded);
        // 缩进按层级算好，界面直接绑宽度。
        Assert.Equal(14, model.Rows[1].Indent);
        Assert.Equal(28, model.Rows[2].Indent);
        Assert.Equal("[0..40)", model.Rows[0].Span);
    }

    [Fact]
    public void CollapsingANodeHidesItsWholeSubtree()
    {
        var model = new SyntaxTableModel();
        model.Load("a + b", Service());

        model.Toggle(1);

        // 第 1 行（语句）折起来：它的两个子节点（2、3）跟着消失，兄弟节点保留。
        Assert.Equal(new[] { 0, 1, 4, 5 }, model.Rows.Select(row => row.Index).ToArray());
        Assert.False(model.Rows.Single(row => row.Index == 1).IsExpanded);
        Assert.Equal(6, model.TotalRows);
        Assert.Equal("显示 4 / 共 6 行", model.Summary);
    }

    [Fact]
    public void SearchIgnoresCollapsedStateAndKeepsAncestorChain()
    {
        var model = new SyntaxTableModel();
        model.Load("a + b", Service());
        model.Toggle(1);

        model.Search = "Identifier";

        // 命中 2（IdentifierNameSyntax）与 3（IdentifierToken），
        // 祖先 0、1 也一起显示——只列命中行的话缩进会跳级，看不出它在哪。
        Assert.Equal(new[] { 0, 1, 2, 3 }, model.Rows.Select(row => row.Index).ToArray());
        // 搜索结果是「筛出来的」，不再给展开器（否则点一下什么也不会变）。
        Assert.All(model.Rows, row => Assert.False(row.HasChildren));
    }

    [Fact]
    public void SearchMatchesKindPropertyAndText()
    {
        var model = new SyntaxTableModel();
        model.Load("a + b", Service());

        // 文本命中：只有那一个标记带 "+"。
        model.Search = "+";

        Assert.Contains(model.Rows, row => row.Index == 3);
        Assert.DoesNotContain(model.Rows, row => row.Index == 2);
    }

    [Fact]
    public void KindFiltersHideTokensAndTrivia()
    {
        var model = new SyntaxTableModel();
        model.Load("a + b", Service());

        model.ShowTokens = false;
        Assert.DoesNotContain(model.Rows, row => row.IsToken);

        model.ShowTrivia = false;
        Assert.DoesNotContain(model.Rows, row => row.IsTrivia);

        // 关掉「节点」之后只剩标记/琐碎：表格变成纯词法视图。
        model.ShowNodes = false;
        Assert.All(model.Rows, row => Assert.True(row.IsToken || row.IsTrivia));
    }

    [Fact]
    public void ExpandAllAndCollapseAllReachBothEnds()
    {
        var model = new SyntaxTableModel();
        model.Load("a + b", Service());

        model.CollapseAll();

        // 根节点保留展开，否则整页只剩一行，用户以为坏了。
        Assert.True(model.Rows.Count > 1);
        Assert.True(model.Rows[0].IsExpanded);
        Assert.False(model.Rows[1].IsExpanded);

        model.ExpandAll();
        Assert.Equal(6, model.Rows.Count);
    }

    [Fact]
    public void SelectRowReportsSourceSpanForTheEditor()
    {
        var model = new SyntaxTableModel();
        model.Load("a + b", Service());
        SyntaxSpan? selected = null;
        model.SpanSelected += (_, span) => selected = span;

        model.SelectRow(2);

        Assert.NotNull(selected);
        Assert.Equal(0, selected!.Start);
        Assert.Equal(1, selected.Length);
    }

    [Fact]
    public void MissingServiceExplainsItselfInsteadOfShowingAnEmptyTable()
    {
        var model = new SyntaxTableModel();

        model.Load("a + b", service: null);

        Assert.True(model.IsEmpty);
        Assert.Empty(model.Rows);
        Assert.Contains("运行查询后", model.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void BlankCodeAndBrokenTreeAlsoExplainThemselves()
    {
        var model = new SyntaxTableModel();

        model.Load("   ", Service());
        Assert.Contains("运行查询后", model.Hint, StringComparison.Ordinal);

        var broken = new FakeInspectionService
        {
            Snapshot = new SyntaxTreeSnapshot([]),
        };
        model.Load("a", broken);
        Assert.True(model.IsEmpty);
        Assert.Contains("没有可显示的语法节点", model.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void LongTextIsFlattenedAndTruncatedToOneLine()
    {
        var snapshot = new SyntaxTreeSnapshot(
        [
            new SyntaxRow(0, -1, 0, "CompilationUnitSyntax", string.Empty, 0, 200, new string('x', 200), false, false, false, 0, 0)
            {
                TypeName = "CompilationUnitSyntax",
            },
        ]);
        var model = new SyntaxTableModel();

        model.Load("code", new FakeInspectionService { Snapshot = snapshot });

        var text = model.Rows[0].Text;
        Assert.EndsWith("…", text, StringComparison.Ordinal);
        Assert.Equal(121, text.Length);
    }

    [Fact]
    public void NewlineInNodeTextIsFoldedSoTheTableKeepsOneRowPerNode()
    {
        var snapshot = new SyntaxTreeSnapshot(
        [
            new SyntaxRow(0, -1, 0, "CompilationUnitSyntax", string.Empty, 0, 10, "a\r\nb\tc", false, false, false, 0, 0)
            {
                TypeName = "CompilationUnitSyntax",
            },
        ]);
        var model = new SyntaxTableModel();

        model.Load("code", new FakeInspectionService { Snapshot = snapshot });

        Assert.Equal("a⏎b c", model.Rows[0].Text);
    }

    private static FakeInspectionService Service() => new() { Snapshot = FakeInspectionService.SmallTree() };
}
