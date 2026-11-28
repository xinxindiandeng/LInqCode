using LinqCode.Core.Help;
using Xunit;

namespace LinqCode.Core.Tests;

public sealed class HelpTests
{
    private static string? Text(string key) => key switch
    {
        "Help.Topic.Start.Title" => "快速开始",
        "Help.Topic.Start.Body" => "按 F5 运行查询。",
        "Help.Topic.Connections.Title" => "连接与数据",
        "Help.Topic.Connections.Body" => "添加 SQLite 连接后即可查询。",
        _ => null,
    };

    [Fact]
    public void TopicsHaveUniqueIdsAndNonEmptyKeys()
    {
        Assert.NotEmpty(HelpCatalog.Topics);
        Assert.Equal(HelpCatalog.Topics.Count, HelpCatalog.Topics.Select(t => t.Id).Distinct().Count());
        Assert.All(HelpCatalog.Topics, topic =>
        {
            Assert.False(string.IsNullOrWhiteSpace(topic.TitleKey));
            Assert.False(string.IsNullOrWhiteSpace(topic.BodyKey));
            Assert.False(string.IsNullOrWhiteSpace(topic.Keywords));
        });
    }

    [Fact]
    public void EmptyQueryReturnsAllTopics()
    {
        Assert.Same(HelpCatalog.Topics, HelpCatalog.Search(null, Text));
        Assert.Same(HelpCatalog.Topics, HelpCatalog.Search("   ", Text));
    }

    [Fact]
    public void SearchMatchesLocalizedTitleAndBody()
    {
        var byTitle = HelpCatalog.Search("快速开始", Text);
        Assert.Contains(byTitle, t => t.Id == "start");

        var byBody = HelpCatalog.Search("sqlite", Text);
        Assert.Contains(byBody, t => t.Id == "connections");
    }

    [Fact]
    public void SearchMatchesKeywordsWhenNoLocalizedText()
    {
        var hits = HelpCatalog.Search("breakpoint", Text);
        Assert.Contains(hits, t => t.Id == "debugging");
    }

    [Fact]
    public void CommandLineTopicAppendsSharedUsageText()
    {
        var cli = HelpCatalog.Find("cli");
        Assert.NotNull(cli);
        var body = HelpCatalog.ResolveBody(cli!, Text);
        Assert.EndsWith(CommandLineHelp.UsageText, body);
        Assert.True(body.Contains("lprun", StringComparison.Ordinal));

        var start = HelpCatalog.Find("start");
        Assert.NotNull(start);
        Assert.Equal("按 F5 运行查询。", HelpCatalog.ResolveBody(start!, Text));
    }

    [Fact]
    public void FindReturnsNullForUnknownId()
    {
        Assert.Null(HelpCatalog.Find("nope"));
        Assert.Null(HelpCatalog.Find(null));
    }

    [Fact]
    public void FeedbackReportIncludesFactsAndDescription()
    {
        var facts = new FeedbackFacts("1.2.3", "WPF", "Windows 11", ".NET 10.0", "zh-CN");
        var text = FeedbackReport.Build(facts, "  点击运行后没有结果  ");

        Assert.Contains("User description:", text, StringComparison.Ordinal);
        Assert.Contains("点击运行后没有结果", text, StringComparison.Ordinal);
        Assert.Contains("Version  : 1.2.3", text, StringComparison.Ordinal);
        Assert.Contains("Frontend : WPF", text, StringComparison.Ordinal);
        Assert.Contains("Language : zh-CN", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FeedbackReportOmitsDescriptionSectionWhenBlank()
    {
        var facts = new FeedbackFacts("1.0.0", "Avalonia", "Linux", ".NET 10.0", "en-US");
        var text = FeedbackReport.Build(facts, "  ");

        Assert.DoesNotContain("User description:", text, StringComparison.Ordinal);
        Assert.Contains("Frontend : Avalonia", text, StringComparison.Ordinal);
    }
}
