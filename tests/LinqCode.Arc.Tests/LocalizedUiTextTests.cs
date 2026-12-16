using System.Globalization;
using LinqCode.Abstractions.Execution;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Results;
using LinqCode.Localization;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>Arc 服务层里面向用户的固定文案必须跟随当前语言，不能在英文界面露出中文。</summary>
[Collection("ArcLocalizationHub")]
public sealed class LocalizedUiTextTests
{
    [Fact]
    public async Task SyntaxInspectionAndCountersUseEnglishResources()
    {
        using var _ = HubFor("en-US");

        var table = new SyntaxTableModel();
        table.Load("a + b", new FakeInspectionService { Snapshot = FakeInspectionService.SmallTree() });
        var detail = table.Detail;
        Assert.Equal("Select a row to inspect its properties.", detail.Hint);

        table.SelectRow(2);
        Assert.Equal(
            new[]
            {
                "Kind", "Roslyn Type", "SyntaxKind", "Property Name", "Span", "Length",
                "Type", "Depth", "Children", "RawKind", "Missing", "Text",
            },
            detail.Properties.Select(property => property.Name).ToArray());
        Assert.Equal("Node", detail.Properties[6].Value);

        table.SelectRow(3);
        Assert.Equal("Token", detail.Properties[6].Value);
        table.SelectRow(5);
        Assert.Equal("Trivia", detail.Properties[6].Value);

        var inspection = new InspectionModel(new FakeInspectionService
        {
            Inspection = FakeInspectionService.TwoTypes(),
        });
        await inspection.LoadAsync("query.dll");
        Assert.Equal("C# pseudocode · 4 lines", inspection.CSharpCountText);
        Assert.Equal("IL · 6 lines", inspection.IlCountText);
        Assert.Equal("Native disassembly · 0 instructions", inspection.NativeCountText);
    }

    [Fact]
    public void GridRowsDocumentCountAndDebugStateUseEnglishResources()
    {
        using var _ = HubFor("en-US");

        var truncated = new GridResult(
            "t", [new GridColumn("A", 100)], [new GridRow([new GridCell("1", 100)])], totalRows: null, hasMore: true);
        Assert.Equal("1+ rows", truncated.RowCountText);

        var partial = new GridResult("t", [new GridColumn("A", 100)], [new GridRow([new GridCell("1", 100)])], totalRows: 5);
        Assert.Equal("1 of 5 rows", partial.RowCountText);

        var host = new ArcDocumentHost(
            new StubCompiler(QueryDoubles.Success()),
            new StubSessionFactory(_ => Task.CompletedTask),
            QueryDoubles.Options,
            post: action => action());
        Assert.Equal("1 documents", host.DocumentCountText);

        var debug = new ArcDebugController(null, _ => { });
        Assert.Equal("Not debugging", debug.StateText);
    }

    private static IDisposable HubFor(string culture)
    {
        var previous = ArcLocalizationHub.Current;
        ArcLocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo(culture));
        return new RestoreHub(previous);
    }

    private sealed class RestoreHub(ILocalizer? previous) : IDisposable
    {
        public void Dispose() => ArcLocalizationHub.Current = previous;
    }
}
