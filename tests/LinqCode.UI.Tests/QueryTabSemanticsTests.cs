using System.Globalization;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 页签下发给编辑器的语义上下文：头部引用、NuGet 还原结果与所选运行时都要带齐，
/// 且还原结果必须按引用签名匹配，避免「新头部 + 旧路径」。
/// </summary>
public sealed class QueryTabSemanticsTests
{
    [Fact]
    public void SemanticOptionsCarryHeaderReferencesAndRuntime()
    {
        var document = new QueryDocument(new QueryHeader { RuntimeVersion = "8.0" }, "1 + 1", hadHeader: false);
        document.Header.References.Add("libs/a.dll");

        var tab = new QueryTabViewModel(document, filePath: null, Local);

        Assert.Equal("8.0", tab.SemanticOptions.RuntimeVersion);
        Assert.Equal(["libs/a.dll"], tab.SemanticOptions.AdditionalReferences);
    }

    [Fact]
    public void RestoredReferencesOnlyApplyWhenReferenceKeyMatches()
    {
        var document = new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false);
        document.Header.NuGetReferences.Add(new NuGetReference("Dapper", "2.1.35"));
        var tab = new QueryTabViewModel(document, filePath: null, Local);

        tab.ApplyRestoredReferences(tab.ReferenceKey, [@"C:\cache\Dapper.dll"]);

        Assert.True(tab.ReferencesRestored);
        Assert.Equal([@"C:\cache\Dapper.dll"], tab.SemanticOptions.AdditionalReferences);

        // 头部换了包：旧路径不能再配给新头部，签名对不上时宁可不给包。
        tab.AddNuGetReference("Newtonsoft.Json", "13.0.3");

        Assert.False(tab.ReferencesRestored);
        Assert.Empty(tab.SemanticOptions.AdditionalReferences);
    }

    [Fact]
    public void RuntimeSelectionFlowsIntoSnapshotOptions()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        tab.Runtime = Assert.Single(QueryTabViewModel.RuntimeOptions, option => option.Version == "10.0");

        Assert.Equal("10.0", tab.SemanticOptions.RuntimeVersion);
    }

    private static ILocalizer Local { get; } =
        Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));
}
