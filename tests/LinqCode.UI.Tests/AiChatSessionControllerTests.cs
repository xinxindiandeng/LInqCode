using LinqCode.Abstractions.Ai;
using LinqCode.UI.Dialogs;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// M3 会话编排的决策逻辑：恢复是否串台、标题取哪条消息、新建后是否复用旧会话。
/// 用内存实现代替文件存储，UI 层测试只认 Abstractions 契约（文件行为由 LinqCode.AI.Tests 覆盖）。
/// </summary>
public sealed class AiChatSessionControllerTests
{
    [Fact]
    public async Task RestoreReturnsActiveSessionForSameDocument()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        var created = await controller.AppendAsync(
            "doc-a", "Script A", "你好", "你好呀", CancellationToken.None);
        Assert.NotNull(created);

        var restored = await new AiChatSessionController(store)
            .RestoreAsync("doc-a", CancellationToken.None);

        Assert.NotNull(restored);
        Assert.Equal(created!.Id, restored!.Id);
        Assert.Equal(2, restored.Turns.Count);
    }

    [Fact]
    public async Task RestoreSkipsSessionBoundToAnotherDocument()
    {
        var store = new InMemorySessionStore();
        var first = new AiChatSessionController(store);
        await first.AppendAsync("doc-a", "Script A", "问题", "回答", CancellationToken.None);

        var second = new AiChatSessionController(store);
        var restored = await second.RestoreAsync("doc-b", CancellationToken.None);

        Assert.Null(restored);
        Assert.Null(second.Current);
    }

    [Fact]
    public async Task RestoreWithoutActivePointerReturnsNull()
    {
        var controller = new AiChatSessionController(new InMemorySessionStore());

        Assert.Null(await controller.RestoreAsync("doc-a", CancellationToken.None));
    }

    [Fact]
    public async Task AppendCreatesSessionTitledByFirstMessage()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);

        var session = await controller.AppendAsync(
            "doc-a", "Script A", "第一行\n第二行", "答案", CancellationToken.None);

        Assert.NotNull(session);
        Assert.Equal("第一行 第二行", session!.Title);
        Assert.Equal("Script A", session.DocumentTitle);
        Assert.Equal(["user", "assistant"], session.Turns.Select(turn => turn.Role));
        Assert.Equal(session.Id, await store.GetActiveSessionIdAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AppendReusesSessionAndKeepsFirstTitle()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);

        var first = await controller.AppendAsync("doc-a", null, "问题一", "回答一", CancellationToken.None);
        var second = await controller.AppendAsync("doc-a", null, "问题二", "回答二", CancellationToken.None);

        Assert.Equal(first!.Id, second!.Id);
        Assert.Equal("问题一", second.Title);
        Assert.Equal(4, second.Turns.Count);
        Assert.Equal(2, store.Written.Count);
    }

    [Fact]
    public async Task ResetStartsFreshSession()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        var first = await controller.AppendAsync("doc-a", null, "旧问题", "旧回答", CancellationToken.None);

        await controller.ResetAsync(CancellationToken.None);

        Assert.Null(controller.Current);
        Assert.Null(await store.GetActiveSessionIdAsync(CancellationToken.None));

        var second = await controller.AppendAsync("doc-a", null, "新问题", "新回答", CancellationToken.None);
        Assert.NotEqual(first!.Id, second!.Id);
        Assert.Equal("新问题", second.Title);
    }

    [Fact]
    public async Task EmptyAssistantAnswerIsNotPersisted()
    {
        var controller = new AiChatSessionController(new InMemorySessionStore());

        Assert.Null(await controller.AppendAsync("doc-a", null, "问题", string.Empty, CancellationToken.None));
        Assert.Null(controller.Current);
    }

    [Fact]
    public async Task DisabledStoreDegradesToNoOp()
    {
        var controller = new AiChatSessionController(store: null);

        Assert.False(controller.IsEnabled);
        Assert.Null(await controller.RestoreAsync("doc-a", CancellationToken.None));
        Assert.Null(await controller.AppendAsync("doc-a", null, "问", "答", CancellationToken.None));
        await controller.ResetAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData("短标题", "短标题")]
    [InlineData("  首行\r\n次行  ", "首行 次行")]
    public void TitleForFlattensLineBreaks(string input, string expected)
    {
        Assert.Equal(expected, AiChatSessionController.TitleFor(input));
    }

    [Fact]
    public async Task ListOrdersByUpdatedAtDescendingAndMarksCurrent()
    {
        var store = new InMemorySessionStore();
        var now = DateTimeOffset.UtcNow;
        store.Seed("old", "旧会话", now.AddHours(-2), turnCount: 1);
        store.Seed("new", "新会话", now.AddMinutes(-5), turnCount: 3);
        var controller = new AiChatSessionController(store);

        await controller.OpenAsync("old", CancellationToken.None);
        var entries = await controller.ListAsync("未命名会话", CancellationToken.None);

        Assert.Equal(["new", "old"], entries.Select(entry => entry.Id));
        Assert.False(entries[0].IsCurrent);
        Assert.True(entries[1].IsCurrent);
        Assert.Equal(3, entries[0].TurnCount);
    }

    [Fact]
    public async Task ListFallsBackToUntitledPlaceholder()
    {
        var store = new InMemorySessionStore();
        store.Seed("blank", "  ", DateTimeOffset.UtcNow, turnCount: 0);
        var controller = new AiChatSessionController(store);

        var entries = await controller.ListAsync("未命名会话", CancellationToken.None);

        Assert.Equal("未命名会话", Assert.Single(entries).Title);
    }

    [Fact]
    public async Task ListIsEmptyWithoutStore()
    {
        var controller = new AiChatSessionController(store: null);

        Assert.Empty(await controller.ListAsync("未命名会话", CancellationToken.None));
    }

    [Fact]
    public async Task OpenLoadsSessionAndMovesActivePointer()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        var first = await controller.AppendAsync("doc-a", null, "第一轮", "回答", CancellationToken.None);
        await controller.ResetAsync(CancellationToken.None);
        var second = await controller.AppendAsync("doc-a", null, "第二轮", "回答", CancellationToken.None);

        var opened = await controller.OpenAsync(first!.Id, CancellationToken.None);

        Assert.Equal(first.Id, opened!.Id);
        Assert.Equal(first.Id, controller.Current!.Id);
        Assert.Equal(first.Id, await store.GetActiveSessionIdAsync(CancellationToken.None));
        Assert.NotEqual(second!.Id, opened.Id);
    }

    [Fact]
    public async Task OpenUnknownSessionKeepsCurrent()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        var created = await controller.AppendAsync("doc-a", null, "问题", "回答", CancellationToken.None);

        Assert.Null(await controller.OpenAsync("missing", CancellationToken.None));
        Assert.Equal(created!.Id, controller.Current!.Id);
    }

    [Fact]
    public async Task RenameUpdatesTitleAndKeepsTurns()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        await controller.AppendAsync("doc-a", null, "原始标题", "回答", CancellationToken.None);

        var renamed = await controller.RenameAsync(controller.Current!.Id, "  改名后的标题  ", CancellationToken.None);

        Assert.Equal("改名后的标题", renamed!.Title);
        Assert.Equal(2, renamed.Turns.Count);
        Assert.Equal("改名后的标题", controller.Current!.Title);
        var entries = await controller.ListAsync("未命名会话", CancellationToken.None);
        Assert.Equal("改名后的标题", Assert.Single(entries).Title);
    }

    [Fact]
    public async Task RenameRejectsBlankTitleWithoutWriting()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        await controller.AppendAsync("doc-a", null, "保留的标题", "回答", CancellationToken.None);
        var writes = store.Written.Count;

        Assert.Null(await controller.RenameAsync(controller.Current!.Id, "  \r\n ", CancellationToken.None));
        Assert.Equal(writes, store.Written.Count);
        Assert.Equal("保留的标题", controller.Current!.Title);
    }

    [Fact]
    public async Task RenameTruncatesOverlongTitle()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        await controller.AppendAsync("doc-a", null, "短", "回答", CancellationToken.None);

        var renamed = await controller.RenameAsync(
            controller.Current!.Id,
            new string('长', 200),
            CancellationToken.None);

        Assert.Equal(AiChatSessionController.MaxTitleLength, renamed!.Title.Length);
    }

    [Fact]
    public async Task DeleteCurrentSessionClearsPointer()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        await controller.AppendAsync("doc-a", null, "要删掉的", "回答", CancellationToken.None);
        var id = controller.Current!.Id;

        Assert.True(await controller.DeleteAsync(id, CancellationToken.None));

        Assert.Null(controller.Current);
        Assert.Null(await store.GetActiveSessionIdAsync(CancellationToken.None));
        Assert.Empty(await controller.ListAsync("未命名会话", CancellationToken.None));
    }

    [Fact]
    public async Task DeleteOtherSessionKeepsActivePointer()
    {
        var store = new InMemorySessionStore();
        var controller = new AiChatSessionController(store);
        var first = await controller.AppendAsync("doc-a", null, "留着", "回答", CancellationToken.None);
        await controller.ResetAsync(CancellationToken.None);
        var second = await controller.AppendAsync("doc-a", null, "删掉", "回答", CancellationToken.None);
        await controller.OpenAsync(first!.Id, CancellationToken.None);

        Assert.True(await controller.DeleteAsync(second!.Id, CancellationToken.None));

        Assert.Equal(first.Id, controller.Current!.Id);
        Assert.Equal(first.Id, await store.GetActiveSessionIdAsync(CancellationToken.None));
        Assert.Single(await controller.ListAsync("未命名会话", CancellationToken.None));
    }

    [Fact]
    public async Task DeleteWithoutStoreReturnsFalse()
    {
        Assert.False(await new AiChatSessionController(store: null)
            .DeleteAsync("any", CancellationToken.None));
    }

    [Fact]
    public void SubtitleShowsLocalTimeAndTurnCount()
    {
        var updated = new DateTimeOffset(2026, 11, 14, 1, 5, 0, TimeSpan.Zero);

        var text = AiSessionText.Summarize(
            updated,
            4,
            "{0:MM-dd HH:mm} · {1} 轮",
            System.Globalization.CultureInfo.InvariantCulture);

        // 时间必须换算到本地时区再显示，直接拿 UTC 会在 UTC+8 机器上差 8 小时。
        Assert.Equal($"11-14 {updated.ToLocalTime():HH:mm} · 4 轮", text);
    }

    [Fact]
    public void TitleForTruncatesLongMessage()
    {
        var title = AiChatSessionController.TitleFor(new string('长', 100));

        Assert.Equal(40, title.Length);
    }

    /// <summary>内存版会话存储；用于验证编排逻辑，不验证文件格式。</summary>
    private sealed class InMemorySessionStore : IAiChatSessionStore
    {
        private readonly Dictionary<string, AiChatSession> _sessions = new(StringComparer.Ordinal);
        private string? _active;

        public string RootDirectory => "/memory";

        public List<string> Written { get; } = [];

        /// <summary>直接塞一条会话，用来构造可控的 UpdatedAt 顺序。</summary>
        public void Seed(string id, string title, DateTimeOffset updatedAt, int turnCount)
        {
            _sessions[id] = new AiChatSession(
                id,
                title,
                updatedAt.AddDays(-1),
                updatedAt,
                null,
                null,
                Enumerable.Range(0, turnCount)
                    .Select(index => new AiChatTurn("user", $"轮 {index}", updatedAt))
                    .ToList());
        }

        public Task<IReadOnlyList<AiChatSessionSummary>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiChatSessionSummary>>(
                _sessions.Values
                    .Select(session => new AiChatSessionSummary(
                        session.Id,
                        session.Title,
                        session.CreatedAt,
                        session.UpdatedAt,
                        session.Turns.Count,
                        session.DocumentId,
                        session.DocumentTitle))
                    .ToList());

        public Task<AiChatSession?> LoadAsync(string id, CancellationToken cancellationToken) =>
            Task.FromResult(_sessions.GetValueOrDefault(id));

        public Task<AiChatSession> CreateAsync(
            string? title,
            string? documentId,
            string? documentTitle,
            CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            var session = new AiChatSession(
                Guid.NewGuid().ToString("N"),
                string.IsNullOrWhiteSpace(title) ? "Session" : title,
                now,
                now,
                documentId,
                documentTitle,
                []);
            _sessions[session.Id] = session;
            _active = session.Id;
            return Task.FromResult(session);
        }

        public Task SaveAsync(AiChatSession session, CancellationToken cancellationToken)
        {
            _sessions[session.Id] = session;
            Written.Add(session.Id);
            _active = session.Id;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string id, CancellationToken cancellationToken)
        {
            _sessions.Remove(id);
            if (string.Equals(_active, id, StringComparison.Ordinal))
            {
                _active = null;
            }

            return Task.CompletedTask;
        }

        public Task<string?> GetActiveSessionIdAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_active);

        public Task SetActiveSessionIdAsync(string? id, CancellationToken cancellationToken)
        {
            _active = id;
            return Task.CompletedTask;
        }
    }
}
