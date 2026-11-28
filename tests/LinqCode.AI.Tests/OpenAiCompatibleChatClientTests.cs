using System.Net;
using System.Text;
using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Providers;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class OpenAiCompatibleChatClientTests
{
    [Fact]
    public async Task StreamsTextFromSse()
    {
        const string sse =
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hel\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"lo\"},\"finish_reason\":\"stop\"}]}\n\n" +
            "data: [DONE]\n\n";
        var handler = new StubHandler((_, _) => SseResponse(sse));
        using var client = Create(handler);

        var text = new StringBuilder();
        string? finish = null;
        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")],
            new ChatOptions { ModelId = "test-model" },
            CancellationToken.None))
        {
            text.Append(update.Text);
            finish ??= update.FinishReason?.Value;
        }

        Assert.Equal("Hello", text.ToString());
        Assert.Equal("stop", finish);
        Assert.EndsWith("/v1/chat/completions", handler.Uris[0].AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("\"model\":\"test-model\"", handler.Bodies[0], StringComparison.Ordinal);
        Assert.Contains("\"stream\":true", handler.Bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssemblesStreamedToolCallArguments()
    {
        const string sse =
            "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"function\":{\"name\":\"get_schema\",\"arguments\":\"{\\\"driver\\\":\"}}]}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"\\\"sqlite\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}\n\n" +
            "data: [DONE]\n\n";
        var handler = new StubHandler((_, _) => SseResponse(sse));
        using var client = Create(handler);

        var calls = new List<FunctionCallContent>();
        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "schema")],
            null,
            CancellationToken.None))
        {
            calls.AddRange(update.Contents.OfType<FunctionCallContent>());
        }

        var call = Assert.Single(calls);
        Assert.Equal("call_1", call.CallId);
        Assert.Equal("get_schema", call.Name);
        Assert.NotNull(call.Arguments);
        Assert.Equal("sqlite", Assert.IsType<JsonElement>(call.Arguments!["driver"]).GetString());
    }

    [Fact]
    public async Task NonStreamingResponseIncludesTextAndToolCalls()
    {
        const string json = """
            {"choices":[{"message":{"content":"Hello","tool_calls":[{"id":"c1","function":{"name":"read_script","arguments":"{}"}}]},"finish_reason":"tool_calls"}]}
            """;
        var handler = new StubHandler((_, _) => JsonResponse(json));
        using var client = Create(handler);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")],
            null,
            CancellationToken.None);

        Assert.Equal("Hello", response.Text);
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
        Assert.Single(response.Messages.SelectMany(message => message.Contents.OfType<FunctionCallContent>()));
        Assert.Contains("\"stream\":false", handler.Bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnauthorizedStatusMapsToAi002()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"error\":{\"message\":\"bad key\"}}", Encoding.UTF8, "application/json"),
        });
        using var client = Create(handler);

        var error = await Assert.ThrowsAsync<AiException>(() =>
            client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], null, CancellationToken.None));

        Assert.Equal(AiErrorCodes.Unauthorized, error.Code);
    }

    [Fact]
    public async Task RedirectToMetadataAddressIsRejected()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Found)
        {
            Headers = { Location = new Uri("https://169.254.169.254/latest/meta-data") },
        });
        using var client = Create(handler);

        var error = await Assert.ThrowsAsync<AiException>(() =>
            client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], null, CancellationToken.None));

        Assert.Equal(AiErrorCodes.EndpointRejected, error.Code);
        Assert.Single(handler.Uris);
    }

    [Fact]
    public async Task StreamsReasoningContentSeparately()
    {
        const string sse =
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"think\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"answer\"},\"finish_reason\":\"stop\"}]}\n\n" +
            "data: [DONE]\n\n";
        var handler = new StubHandler((_, _) => SseResponse(sse));
        using var client = Create(handler);

        var reasoning = new StringBuilder();
        var text = new StringBuilder();
        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")],
            null,
            CancellationToken.None))
        {
            foreach (var item in update.Contents.OfType<TextReasoningContent>())
            {
                reasoning.Append(item.Text);
            }

            text.Append(update.Text);
        }

        Assert.Equal("think", reasoning.ToString());
        Assert.Equal("answer", text.ToString());
    }

    [Fact]
    public async Task RetriesRetryableStatus()
    {
        const string sse =
            "data: {\"choices\":[{\"delta\":{\"content\":\"ok\"},\"finish_reason\":\"stop\"}]}\n\n" +
            "data: [DONE]\n\n";
        var handler = new StubHandler((_, index) => index == 0
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{\"error\":{\"message\":\"busy\"}}", Encoding.UTF8, "application/json"),
            }
            : SseResponse(sse));
        using var client = Create(
            handler,
            new AiModuleOptions
            {
                Endpoint = "https://ai.test/v1",
                Model = "gpt-test",
                MaxRetries = 1,
                RetryBaseDelay = TimeSpan.FromMilliseconds(1),
            });

        var text = new StringBuilder();
        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")],
            null,
            CancellationToken.None))
        {
            text.Append(update.Text);
        }

        Assert.Equal("ok", text.ToString());
        Assert.Equal(2, handler.Uris.Count);
    }

    [Fact]
    public async Task DoesNotRetryBadRequest()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("{\"error\":{\"message\":\"bad\"}}", Encoding.UTF8, "application/json"),
        });
        using var client = Create(
            handler,
            new AiModuleOptions
            {
                Endpoint = "https://ai.test/v1",
                Model = "gpt-test",
                MaxRetries = 2,
                RetryBaseDelay = TimeSpan.FromMilliseconds(1),
            });

        await Assert.ThrowsAsync<AiException>(() =>
            client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], null, CancellationToken.None));

        Assert.Single(handler.Uris);
    }

    private static OpenAiCompatibleChatClient Create(StubHandler handler) =>
        Create(handler, new AiModuleOptions { Endpoint = "https://ai.test/v1", Model = "gpt-test" });

    private static OpenAiCompatibleChatClient Create(StubHandler handler, AiModuleOptions options)
    {
        var validator = new EndpointValidator((host, _) => Task.FromResult(new[]
        {
            IPAddress.TryParse(host, out var parsed) ? parsed : IPAddress.Parse("93.184.216.34"),
        }));
        return new OpenAiCompatibleChatClient(
            options,
            "test-key",
            validator,
            handler);
    }

    private static HttpResponseMessage SseResponse(string sse) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(sse, Encoding.UTF8, "text/event-stream"),
    };

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(
        Func<HttpRequestMessage, int, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Uri> Uris { get; } = [];

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Uris.Add(request.RequestUri!);
            Bodies.Add(request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken));
            return responder(request, Bodies.Count - 1);
        }
    }
}