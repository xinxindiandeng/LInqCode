using LinqCode.Abstractions.Ai;
using LinqCode.AI.Sessions;
using Xunit;

namespace LinqCode.AI.Tests;

/// <summary>
/// M3 会话持久化：GUID 目录沙箱、只落盘 user/assistant 文本、规模上限、活动指针。
/// 这些约束是隐私承诺的一部分，必须有行为级断言而不是"能编译"。
/// </summary>
public sealed class AiChatSessionStoreTests
{
    [Fact]
    public async Task CreateWritesSandboxedFileAndActivePointer()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);

        var session = await store.CreateAsync(
            title: null,
            documentId: "doc-1",
            documentTitle: "Script 1",
            CancellationToken.None);

        Assert.Equal(32, session.Id.Length);
        Assert.Equal("Session", session.Title);
        Assert.Equal("doc-1", session.DocumentId);
        Assert.Equal("Script 1", session.DocumentTitle);

        var path = Path.Combine(store.RootDirectory, session.Id + ".json");
        Assert.True(File.Exists(path), "会话应写在沙箱目录内");
        Assert.False(File.Exists(path + ".tmp"), "原子写入不应残留临时文件");
        Assert.Equal(session.Id, await store.GetActiveSessionIdAsync(CancellationToken.None));

        var loaded = await store.LoadAsync(session.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal("Script 1", loaded!.DocumentTitle);
    }

    [Fact]
    public async Task OnlyUserAndAssistantTurnsArePersisted()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);
        var created = await store.CreateAsync(null, null, null, CancellationToken.None);

        await store.SaveAsync(
            created with
            {
                Turns =
                [
                    new AiChatTurn("user", "读取脚本", DateTimeOffset.UtcNow),
                    new AiChatTurn("assistant", "好的", DateTimeOffset.UtcNow),
                    new AiChatTurn("system", "内部提示词不应落盘", DateTimeOffset.UtcNow),
                    new AiChatTurn("tool", "工具参数与结果不落盘", DateTimeOffset.UtcNow),
                    new AiChatTurn("assistant", "   ", DateTimeOffset.UtcNow),
                ],
            },
            CancellationToken.None);

        var json = await File.ReadAllTextAsync(
            Path.Combine(store.RootDirectory, created.Id + ".json"));
        Assert.DoesNotContain("内部提示词不应落盘", json, StringComparison.Ordinal);
        Assert.DoesNotContain("工具参数与结果不落盘", json, StringComparison.Ordinal);

        var loaded = await store.LoadAsync(created.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal(["user", "assistant"], loaded!.Turns.Select(turn => turn.Role));
        Assert.Equal("读取脚本", loaded.Turns[0].Content);
    }

    [Fact]
    public async Task TurnAndSessionLimitsAreApplied()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);
        var created = await store.CreateAsync(null, null, null, CancellationToken.None);

        var longTurn = new string('x', 70_000);
        var turns = new List<AiChatTurn>();
        for (var index = 0; index < 410; index++)
        {
            turns.Add(new AiChatTurn("user", longTurn, DateTimeOffset.UtcNow));
        }

        await store.SaveAsync(created with { Turns = turns }, CancellationToken.None);
        var loaded = await store.LoadAsync(created.Id, CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.True(loaded!.Turns.Count <= 400, $"轮次上限被突破：{loaded.Turns.Count}");
        Assert.All(loaded.Turns, turn => Assert.True(turn.Content.Length <= 64 * 1024));
        var total = loaded.Turns.Sum(turn => turn.Content.Length);
        Assert.True(total <= 512 * 1024, $"单会话字符上限被突破：{total}");
    }

    [Fact]
    public async Task TitleIsNormalizedAndTrimmed()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);

        var multiline = await store.CreateAsync("第一行\r\n第二行", null, null, CancellationToken.None);
        Assert.Equal("第一行 第二行", multiline.Title);

        var longTitle = await store.CreateAsync(new string('a', 200), null, null, CancellationToken.None);
        Assert.Equal(80, longTitle.Title.Length);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("..\\escape")]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public async Task InvalidIdsAreRejectedOrIgnored(string id)
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.SaveAsync(
                new AiChatSession(id, "t", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, []),
                CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(
            () => store.SetActiveSessionIdAsync(id, CancellationToken.None));
        Assert.Null(await store.LoadAsync(id, CancellationToken.None));
        await store.DeleteAsync(id, CancellationToken.None);
    }

    [Fact]
    public async Task ListSummarizesAndOrdersByUpdatedAt()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);

        var older = await store.CreateAsync("older", null, null, CancellationToken.None);
        var newer = await store.CreateAsync("newer", null, null, CancellationToken.None);
        await store.SaveAsync(
            older with
            {
                UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-5),
                Turns = [new AiChatTurn("user", "one", DateTimeOffset.UtcNow)],
            },
            CancellationToken.None);
        await store.SaveAsync(
            newer with
            {
                UpdatedAt = DateTimeOffset.UtcNow,
                Turns =
                [
                    new AiChatTurn("user", "one", DateTimeOffset.UtcNow),
                    new AiChatTurn("assistant", "two", DateTimeOffset.UtcNow),
                ],
            },
            CancellationToken.None);

        var list = await store.ListAsync(CancellationToken.None);

        Assert.Equal(["newer", "older"], list.Select(item => item.Title));
        Assert.Equal(2, list[0].TurnCount);
        Assert.Equal(1, list[1].TurnCount);
    }

    [Fact]
    public async Task CorruptFilesAreSkippedWithoutThrowing()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);
        var valid = await store.CreateAsync("valid", null, null, CancellationToken.None);

        var corruptId = Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(
            Path.Combine(store.RootDirectory, corruptId + ".json"),
            "{ this is not json");
        await File.WriteAllTextAsync(
            Path.Combine(store.RootDirectory, "not-a-guid.json"),
            "{}");

        var list = await store.ListAsync(CancellationToken.None);
        Assert.Single(list);
        Assert.Equal(valid.Id, list[0].Id);
        Assert.Null(await store.LoadAsync(corruptId, CancellationToken.None));
    }

    [Fact]
    public async Task DeletingActiveSessionClearsPointer()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);
        var session = await store.CreateAsync(null, null, null, CancellationToken.None);
        Assert.Equal(session.Id, await store.GetActiveSessionIdAsync(CancellationToken.None));

        await store.DeleteAsync(session.Id, CancellationToken.None);

        Assert.Null(await store.GetActiveSessionIdAsync(CancellationToken.None));
        Assert.Null(await store.LoadAsync(session.Id, CancellationToken.None));
    }

    [Fact]
    public async Task ActivePointerIgnoresMissingSession()
    {
        using var directory = new TempDirectory();
        using var store = CreateStore(directory);
        var session = await store.CreateAsync(null, null, null, CancellationToken.None);

        File.Delete(Path.Combine(store.RootDirectory, session.Id + ".json"));

        Assert.Null(await store.GetActiveSessionIdAsync(CancellationToken.None));
        Assert.Empty(await store.ListAsync(CancellationToken.None));
    }

    private static FileAiChatSessionStore CreateStore(TempDirectory directory) =>
        new(new AiModuleOptions { DataRoot = directory.Path });
}
