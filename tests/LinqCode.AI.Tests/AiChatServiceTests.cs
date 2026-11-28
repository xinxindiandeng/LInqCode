using System.Runtime.CompilerServices;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Approval;
using LinqCode.AI.Chat;
using LinqCode.AI.Providers;
using LinqCode.AI.Safety;
using LinqCode.AI.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class AiChatServiceTests
{
    [Fact]
    public async Task StreamsTextThenCompletion()
    {
        var client = new FakeChatClient((_, _, _) => Stream(
            new ChatResponseUpdate(ChatRole.Assistant, "Hel"),
            new ChatResponseUpdate(ChatRole.Assistant, "lo") { FinishReason = ChatFinishReason.Stop }));
        var service = Create(client);

        var events = await CollectAsync(service, Request("hi"), CancellationToken.None);

        Assert.Collection(
            events,
            item => Assert.Equal("Hel", Assert.IsType<AiTextDelta>(item).Text),
            item => Assert.Equal("lo", Assert.IsType<AiTextDelta>(item).Text),
            item => Assert.Equal("stop", Assert.IsType<AiCompleted>(item).FinishReason));
    }

    [Fact]
    public async Task ProviderErrorBecomesClassifiedFailure()
    {
        var client = new FakeChatClient((_, _, _) => Fail(
            new AiException(AiErrorCodes.Unauthorized, "bad key")));
        var service = Create(client);

        var events = await CollectAsync(service, Request("hi"), CancellationToken.None);

        var failed = Assert.IsType<AiFailed>(Assert.Single(events));
        Assert.Equal(AiErrorCodes.Unauthorized, failed.ErrorCode);
    }

    [Fact]
    public async Task ExternalCancellationStopsStream()
    {
        var client = new FakeChatClient((_, _, token) => BlockingStream(token));
        var service = Create(client);
        using var cancellation = new CancellationTokenSource();
        await using var enumerator = service
            .SendAsync(Request("hi"), cancellation.Token)
            .GetAsyncEnumerator();

        Assert.True(await enumerator.MoveNextAsync());
        Assert.IsType<AiTextDelta>(enumerator.Current);
        cancellation.Cancel();

        var stopped = false;
        try
        {
            stopped = !await enumerator.MoveNextAsync();
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }

        Assert.True(stopped);
    }

    [Fact]
    public async Task RequestTimeoutBecomesAi004()
    {
        var client = new FakeChatClient((_, _, token) => BlockingStream(token));
        var service = Create(client, options => options with { RequestTimeout = TimeSpan.FromMilliseconds(80) });

        var events = await CollectAsync(service, Request("hi"), CancellationToken.None);

        Assert.Equal("hi", Assert.IsType<AiTextDelta>(events[0]).Text);
        Assert.Equal(AiErrorCodes.Timeout, Assert.IsType<AiFailed>(events[^1]).ErrorCode);
    }

    [Fact]
    public async Task EmptyMessageIsRejectedBeforeProviderCall()
    {
        var called = false;
        var client = new FakeChatClient((_, _, _) =>
        {
            called = true;
            return Stream(new ChatResponseUpdate(ChatRole.Assistant, "x"));
        });
        var service = Create(client);

        var events = await CollectAsync(service, Request("  "), CancellationToken.None);

        Assert.Equal(AiErrorCodes.InvalidRequest, Assert.IsType<AiFailed>(Assert.Single(events)).ErrorCode);
        Assert.False(called);
    }

    [Fact]
    public async Task OversizedHistoryIsTrimmedToBudget()
    {
        List<ChatMessage>? captured = null;
        var client = new FakeChatClient((messages, _, _) =>
        {
            captured = messages.ToList();
            return Stream(new ChatResponseUpdate(ChatRole.Assistant, "x"));
        });
        var service = Create(client, options => options with { MaxHistoryMessages = 1 });
        var request = new AiChatRequest(
            "hi",
            null,
            [new AiChatMessage("user", "a"), new AiChatMessage("assistant", "b")]);

        var events = await CollectAsync(service, request, CancellationToken.None);

        Assert.IsType<AiCompleted>(events[^1]);
        Assert.NotNull(captured);
        Assert.Equal(3, captured.Count);
        Assert.Equal("b", captured[1].Text);
        Assert.Equal("hi", captured[2].Text);
    }

    private static AiChatService Create(
        IChatClient client,
        Func<AiModuleOptions, AiModuleOptions>? configure = null,
        AiToolCatalog? tools = null,
        IAiSkillCatalog? skills = null,
        IAiMemoryStore? memory = null,
        IAiContextProvider? context = null,
        IAiSettingsService? settings = null)
    {
        var options = configure?.Invoke(new AiModuleOptions()) ?? new AiModuleOptions();
        return new AiChatService(
            new FakeProvider(client),
            options,
            NullLogger<AiChatService>.Instance,
            tools: tools,
            settings: settings,
            skills: skills,
            memory: memory,
            context: context);
    }

    [Fact]
    public async Task ToolCallsEmitTimelineAndFeedResultsBack()
    {
        var seen = new List<List<ChatMessage>>();
        var call = new FunctionCallContent(
            "call-1",
            "read_script",
            new Dictionary<string, object?>());
        var client = new FakeChatClient((messages, _, _) =>
        {
            seen.Add(messages.ToList());
            return seen.Count == 1
                ? Stream(new ChatResponseUpdate(ChatRole.Assistant, [call])
                {
                    FinishReason = ChatFinishReason.ToolCalls,
                })
                : Stream(new ChatResponseUpdate(ChatRole.Assistant, "done"));
        });
        var tools = new AiToolCatalog(
            new AiModuleOptions(),
            new FakeWorkspace("var x = 1;"),
            new ApprovalGate(new DenyPrompt()));
        var service = Create(client, tools: tools);

        var events = await CollectAsync(service, Request("read it"), CancellationToken.None);

        var toolCall = Assert.Single(events.OfType<AiToolCallEvent>());
        Assert.Equal("read_script", toolCall.ToolName);
        var toolResult = Assert.Single(events.OfType<AiToolResultEvent>());
        Assert.True(toolResult.Success);
        Assert.Contains("var x = 1;", toolResult.Summary, StringComparison.Ordinal);
        Assert.Equal("done", events.OfType<AiTextDelta>().Last().Text);
        Assert.Equal(2, seen.Count);
        Assert.Contains(
            seen[1],
            message => message.Role == ChatRole.Tool &&
                message.Contents.OfType<FunctionResultContent>().Any());
    }

    [Fact]
    public async Task ReasoningContentIsStreamedSeparately()
    {
        var client = new FakeChatClient((_, _, _) => Stream(
            new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent("why")]),
            new ChatResponseUpdate(ChatRole.Assistant, "answer")));
        var service = Create(client);

        var events = await CollectAsync(service, Request("hi"), CancellationToken.None);

        Assert.Equal("why", Assert.IsType<AiReasoningDelta>(events[0]).Text);
        Assert.Equal("answer", Assert.IsType<AiTextDelta>(events[1]).Text);
    }

    [Fact]
    public async Task SystemPromptIncludesSkillsMemoryAndContext()
    {
        string? system = null;
        var client = new FakeChatClient((messages, _, _) =>
        {
            system = messages.First().Text;
            return Stream(new ChatResponseUpdate(ChatRole.Assistant, "ok"));
        });
        var service = Create(
            client,
            skills: new FakeSkills(),
            memory: new FakeMemory(),
            context: new FakeContext());

        await CollectAsync(service, Request("hi"), CancellationToken.None);

        Assert.NotNull(system);
        Assert.Contains("sql-analysis", system, StringComparison.Ordinal);
        Assert.Contains("remember this", system, StringComparison.Ordinal);
        Assert.Contains("SalesDb", system, StringComparison.Ordinal);
        Assert.Contains("selection text", system, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NullProfileTemperatureOmitsTemperature()
    {
        ChatOptions? captured = null;
        var client = new FakeChatClient((_, options, _) =>
        {
            captured = options;
            return Stream(new ChatResponseUpdate(ChatRole.Assistant, "ok"));
        });
        var settings = new FakeSettings(new AiSettingsSnapshot(
            "p",
            [new AiProfile("p", "P", "https://ai.test/v1", "m", "k", null, 1024, 60)]));
        var service = Create(client, settings: settings);

        await CollectAsync(service, Request("hi"), CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Null(captured.Temperature);
    }

    private static AiChatRequest Request(string message) => new(message);

    private static async Task<List<AiChatEvent>> CollectAsync(
        IAiAssistant assistant,
        AiChatRequest request,
        CancellationToken cancellationToken)
    {
        var events = new List<AiChatEvent>();
        await foreach (var item in assistant.SendAsync(request, cancellationToken))
        {
            events.Add(item);
        }

        return events;
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Stream(
        params ChatResponseUpdate[] updates)
    {
        foreach (var update in updates)
        {
            await Task.Yield();
            yield return update;
        }
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Fail(AiException exception)
    {
        await Task.Yield();
        if (exception is null)
        {
            yield break;
        }

        throw exception;
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> BlockingStream(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant, "hi");
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
    }

    private sealed class DenyPrompt : IAiApprovalPrompt
    {
        public Task<AiApprovalDecision> RequestAsync(
            AiApprovalRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(AiApprovalDecision.Denied);
    }

    private sealed class FakeSkills : IAiSkillCatalog
    {
        public string RootDirectory => string.Empty;

        public Task<IReadOnlyList<AiSkillInfo>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiSkillInfo>>(
            [
                new("sql-analysis", "SQL", "Analyze SQL", "1.0", ["/sql"], true, true),
            ]);

        public Task<string?> LoadPromptAsync(string skillId, CancellationToken cancellationToken) =>
            Task.FromResult<string?>("Use real schema.");

        public Task SetEnabledAsync(string skillId, bool enabled, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class FakeMemory : IAiMemoryStore
    {
        public string RootDirectory => string.Empty;

        public int MaxChars => 1024;

        public Task<IReadOnlyList<AiMemoryInfo>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiMemoryInfo>>(
            [
                new("main", 12, true, DateTimeOffset.UnixEpoch),
            ]);

        public Task<string?> ReadAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);

        public Task<string?> ReadActiveAsync(CancellationToken cancellationToken) =>
            Task.FromResult<string?>("remember this");

        public Task WriteAsync(
            string name,
            string content,
            bool append,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task SetActiveAsync(string name, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task DeleteAsync(string name, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class FakeContext : IAiContextProvider
    {
        public Task<AiContextSnapshot> GetSnapshotAsync(
            bool includeSelection,
            bool includeLastRun,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AiContextSnapshot(
                "doc-1",
                2,
                includeSelection
                    ? new AiEditorSelection("selection text", 1, 1, 1, 15, 0, 14)
                    : null,
                "SalesDb",
                includeLastRun ? "1 row" : null));
    }

    private sealed class FakeSettings(AiSettingsSnapshot snapshot) : IAiSettingsService
    {
        public AiSettingsSnapshot Current { get; } = snapshot;

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public Task SaveAsync(AiSettingsSnapshot value, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task SetApiKeyAsync(string profileId, string apiKey, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<bool> HasApiKeyAsync(string profileId, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<AiConnectionTestResult> TestAsync(
            string profileId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AiConnectionTestResult(true, "ok"));
    }

    private sealed class FakeProvider(IChatClient client) : IAiChatClientProvider
    {
        public Task<IChatClient> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(client);
    }

    private sealed class FakeChatClient(
        Func<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> stream)
        : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            stream(messages, options, cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}