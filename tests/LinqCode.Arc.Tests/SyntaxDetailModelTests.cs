using LinqCode.Arc.Services.Output;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 语法页的三方联动：表格选中 → 属性栏/路径栏/关系图，以及「种类过滤后图还得连通」。
/// </summary>
public sealed class SyntaxDetailModelTests
{
    [Fact]
    public void PropertiesUseAFixedOrderSoMovingBetweenNodesIsComparable()
    {
        var (model, detail) = Loaded();

        model.SelectRow(2);

        Assert.Equal(12, detail.Properties.Count);
        Assert.True(detail.HasSelection);
        Assert.Equal("种类", detail.Properties[0].Name);
        Assert.Equal("IdentifierNameSyntax", detail.Properties[0].Value);
        Assert.Equal("SyntaxKind", detail.Properties[2].Name);
        Assert.Equal("属性名", detail.Properties[3].Name);
        Assert.Equal("Expression", detail.Properties[3].Value);
        Assert.Equal("类型", detail.Properties[6].Name);
        Assert.Equal("节点", detail.Properties[6].Value);
        Assert.Equal("文本", detail.Properties[11].Name);
        Assert.Equal("a", detail.Properties[11].Value);
    }

    [Fact]
    public void PathRunsFromRootAndMarksOnlyTheFirstSegment()
    {
        var (model, detail) = Loaded();

        model.SelectRow(2);

        Assert.Equal(new[] { 0, 1, 2 }, detail.Path.Select(segment => segment.RowIndex).ToArray());
        Assert.True(detail.Path[0].IsFirst);
        Assert.False(detail.Path[1].IsFirst);
        Assert.Equal("CompilationUnitSyntax", detail.Path[0].Label);
    }

    [Fact]
    public void SelectingARowTellsBothTheEditorAndTheOtherPanes()
    {
        var (model, _) = Loaded();
        var spans = new List<SyntaxSpan>();
        var selections = new List<int>();
        model.SpanSelected += (_, span) => spans.Add(span);
        model.SelectionChanged += (_, index) => selections.Add(index);

        model.SelectRow(3);

        Assert.Equal(3, model.SelectedRowIndex);
        Assert.Single(spans);
        Assert.Equal(2, spans[0].Start);
        Assert.Equal(1, spans[0].Length);
        Assert.Single(selections);
        Assert.Equal(3, selections[0]);
    }

    [Fact]
    public void ClearingSelectionTakesTheDetailPanelBackToItsPrompt()
    {
        var (model, detail) = Loaded();
        model.SelectRow(1);

        model.ClearSelection();

        Assert.Equal(-1, model.SelectedRowIndex);
        Assert.False(detail.HasSelection);
        Assert.Empty(detail.Path);
    }

    [Fact]
    public void GraphMirrorsTheVisibleRowsAndKeepsTheirLevels()
    {
        var (model, _) = Loaded();

        Assert.Equal(model.Rows.Count, model.GraphNodes.Count);
        Assert.Equal("CompilationUnitSyntax", model.GraphTitle);

        var token = model.GraphNodes.Single(node => node.RowIndex == 3);
        Assert.Equal(1, token.ParentRowIndex);
        Assert.Equal(2, token.Level);
        Assert.Equal(SyntaxNodeRole.Token, token.Role);
        // 标记优先显示源码文本：图上读作「+」比读作「PlusToken」直观。
        Assert.Equal("+", token.Label);
        Assert.Contains("OperatorToken", token.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void HidingTokensDropsTheirBoxes()
    {
        var (model, _) = Loaded();

        model.ShowTokens = false;

        Assert.DoesNotContain(model.GraphNodes, node => node.RowIndex == 3);
        Assert.Equal(model.Rows.Count, model.GraphNodes.Count);
    }

    [Fact]
    public void HidingNodesReparentsSurvivorsToTheRootInsteadOfPointingAtNothing()
    {
        var (model, _) = Loaded();

        model.ShowNodes = false;

        // 只剩标记与琐碎：它们的祖先全被藏了，父指针必须落到 -1，否则布局会画出一堆断线。
        Assert.All(model.GraphNodes, node =>
        {
            Assert.Equal(-1, node.ParentRowIndex);
            Assert.Equal(0, node.Level);
        });
    }

    [Fact]
    public void FoldingAwayTheSelectedRowClearsTheSelection()
    {
        var (model, detail) = Loaded();
        model.SelectRow(3);

        // 关掉标记，选中的那一行从表里消失。
        model.ShowTokens = false;

        Assert.Equal(-1, model.SelectedRowIndex);
        Assert.False(detail.HasSelection);
    }

    [Fact]
    public void ReloadingTheTreeResetsEverything()
    {
        var (model, detail) = Loaded();
        model.SelectRow(2);

        model.Load("a + b", Service());

        Assert.Equal(-1, model.SelectedRowIndex);
        Assert.False(detail.HasSelection);
        Assert.Equal(6, model.GraphNodes.Count);
    }

    private static (SyntaxTableModel Model, SyntaxDetailModel Detail) Loaded()
    {
        var model = new SyntaxTableModel();
        model.Load("a + b", Service());
        return (model, model.Detail);
    }

    private static FakeInspectionService Service() => new() { Snapshot = FakeInspectionService.SmallTree() };
}
