using System.Globalization;
using LinqCode.Abstractions.Ai;
using LinqCode.Localization;
using LinqCode.UI.Dialogs;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// MCP 表单 ↔ 配置的转换。这里守的是「界面上填的东西 == 子进程真正收到的参数」，
/// 一旦参数拆分规则与 argv 不一致，用户会看到保存成功但启动参数错位。
/// </summary>
public sealed class AiMcpServerDraftTests
{
    [Fact]
    public void StdioDraftRoundTripsArgumentsAsLines()
    {
        var config = new AiMcpServerConfig(
            "demo",
            "Demo",
            AiMcpTransport.Stdio,
            "node",
            ["server.js", "--flag", "a b"],
            @"C:\work",
            string.Empty,
            Enabled: true);

        var draft = AiMcpServerDraft.From(config);

        Assert.True(draft.IsStdio);
        Assert.Equal(["server.js", "--flag", "a b"], AiMcpServerDraft.SplitArguments(draft.ArgumentsText));

        var restored = draft.ToConfig();
        Assert.Equal(config.Id, restored.Id);
        Assert.Equal(config.Transport, restored.Transport);
        Assert.Equal(config.Command, restored.Command);
        Assert.Equal(config.Arguments, restored.Arguments);
        Assert.Equal(config.WorkingDirectory, restored.WorkingDirectory);
        Assert.Equal(string.Empty, restored.Endpoint);
        Assert.True(restored.Enabled);
    }

    [Fact]
    public void HttpDraftKeepsOnlyEndpoint()
    {
        var config = new AiMcpServerConfig(
            "remote",
            "Remote",
            AiMcpTransport.Http,
            string.Empty,
            [],
            string.Empty,
            "https://example.com/mcp",
            Enabled: false);

        var draft = AiMcpServerDraft.From(config);
        Assert.False(draft.IsStdio);

        var restored = draft.ToConfig();
        Assert.Equal("https://example.com/mcp", restored.Endpoint);
        Assert.Equal(string.Empty, restored.Command);
        Assert.Empty(restored.Arguments);
        Assert.Equal(string.Empty, restored.WorkingDirectory);
        Assert.False(restored.Enabled);
    }

    [Fact]
    public void SplitArgumentsSkipsBlankLinesAndTrims()
    {
        var arguments = AiMcpServerDraft.SplitArguments("  one \r\n\r\n\ttwo\t\n   \nthree");

        Assert.Equal(["one", "two", "three"], arguments);
    }

    [Fact]
    public void SplitArgumentsHandlesEmptyText()
    {
        Assert.Empty(AiMcpServerDraft.SplitArguments(null));
        Assert.Empty(AiMcpServerDraft.SplitArguments("   "));
    }

    [Fact]
    public void ValidateRequiresName()
    {
        var draft = new AiMcpServerDraft { Command = "node" };

        Assert.Equal("请填写服务器名称。", draft.Validate());
    }

    [Fact]
    public void ValidateRequiresCommandForStdio()
    {
        var draft = new AiMcpServerDraft { Name = "Demo" };

        Assert.Equal("stdio 服务器必须填写启动命令。", draft.Validate());
    }

    [Fact]
    public void ValidateRejectsUnknownTransport()
    {
        var draft = new AiMcpServerDraft { Name = "Demo", Transport = "pipe", Command = "node" };

        Assert.Contains("不支持的传输方式", draft.Validate(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://example.com/mcp")]
    [InlineData("example.com/mcp")]
    [InlineData("file:///c:/mcp.json")]
    public void ValidateRejectsInvalidEndpoint(string endpoint)
    {
        var draft = new AiMcpServerDraft
        {
            Name = "Remote",
            Transport = AiMcpTransport.Http,
            Endpoint = endpoint,
        };

        Assert.NotNull(draft.Validate());
    }

    [Theory]
    [InlineData("http://localhost:5178/mcp")]
    [InlineData("https://example.com/mcp")]
    public void ValidateAcceptsHttpEndpoints(string endpoint)
    {
        var draft = new AiMcpServerDraft
        {
            Name = "Remote",
            Transport = AiMcpTransport.Http,
            Endpoint = endpoint,
        };

        Assert.Null(draft.Validate());
    }

    [Theory]
    [InlineData("demo-server", true)]
    [InlineData("demo_1", true)]
    [InlineData("9lives", true)]
    // 大小写不拦：配置层会统一转小写，UI 提前拒绝反而与保存结果矛盾。
    [InlineData("Demo-Server", true)]
    [InlineData("-demo", false)]
    [InlineData("demo server", false)]
    [InlineData("", false)]
    [InlineData("0123456789012345678901234567890123", false)]
    public void ValidIdFollowsServerNamingRule(string id, bool expected)
    {
        Assert.Equal(expected, AiMcpServerDraft.IsValidId(id));
    }

    [Fact]
    public void ValidateRejectsInvalidIdEvenWhenOtherFieldsAreFine()
    {
        var draft = new AiMcpServerDraft
        {
            Id = "Bad Id",
            Name = "Demo",
            Command = "node",
        };

        Assert.Contains("服务器 ID", draft.Validate(), StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateAcceptsNewDraftWithEmptyId()
    {
        // 新服务器不填 ID：由配置层按名称生成，UI 不该强迫用户先起 id。
        var draft = new AiMcpServerDraft { Name = "Demo", Command = "node" };

        Assert.Null(draft.Validate());
    }

    [Fact]
    public void UpsertReplacesInPlaceAndKeepsOrder()
    {
        var first = Server("a", "A");
        var second = Server("b", "B");
        var updated = Server("b", "B2");

        var result = AiMcpServerDraft.Upsert([first, second], updated, replacingId: "b");

        Assert.Equal(2, result.Count);
        Assert.Same(first, result[0]);
        Assert.Same(updated, result[1]);
    }

    [Fact]
    public void UpsertAppendsWhenIdIsNew()
    {
        var first = Server("a", "A");
        var added = Server("b", "B");

        var result = AiMcpServerDraft.Upsert([first], added);

        Assert.Equal(2, result.Count);
        Assert.Same(added, result[1]);
    }

    [Fact]
    public void UpsertReplacesByIdWhenReplacingKeyIsNotGiven()
    {
        var first = Server("a", "A");
        var updated = Server("a", "A2");

        var result = AiMcpServerDraft.Upsert([first], updated);

        Assert.Single(result);
        Assert.Same(updated, result[0]);
    }

    [Fact]
    public void UpsertAppendsEmptyIdDraftWithoutReplacingOthers()
    {
        // 编辑窗口里「新增」的草稿 Id 为空：必须追加，不能误替换第一条。
        var first = Server("a", "A");
        var draft = Server(string.Empty, "New");

        var result = AiMcpServerDraft.Upsert([first], draft);

        Assert.Equal(2, result.Count);
        Assert.Same(first, result[0]);
        Assert.Same(draft, result[1]);
    }

    private static AiMcpServerConfig Server(string id, string name) => new(
        id,
        name,
        AiMcpTransport.Stdio,
        "node",
        [],
        string.Empty,
        string.Empty,
        Enabled: true);

    [Fact]
    public void ValidateUsesActiveCultureResources()
    {
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));
        var chinese = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

        Assert.Equal("Server name is required.", new AiMcpServerDraft().Validate(english));
        Assert.Equal("请填写服务器名称。", new AiMcpServerDraft().Validate(chinese));

        var badTransport = new AiMcpServerDraft { Name = "Demo", Transport = "pipe", Command = "node" };
        Assert.Equal("Unsupported transport: pipe", badTransport.Validate(english));
    }
}
