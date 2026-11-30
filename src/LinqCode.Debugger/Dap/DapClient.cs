using System.Text;
using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

internal static class DapJson
{
    public static string? String(JsonNode? body, string name) =>
        body?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static int? Int(JsonNode? body, string name) =>
        body?[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    public static bool Bool(JsonNode? body, string name) =>
        body?[name] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    public static JsonArray? Array(JsonNode? body, string name) => body?[name] as JsonArray;
}

/// <summary>DAP 帧协议：Content-Length 头 + UTF-8 JSON。请求与响应按 seq 关联，事件走独立队列。</summary>
internal sealed partial class DapClient : IAsyncDisposable
{
    private const int MaxMessageBytes = 32 * 1024 * 1024;
    // 单请求兜底超时：DAP 请求都是快速响应型（长等待靠 stopped 事件），适配器卡死时不能无限挂起。
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Dictionary<int, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly byte[] _buffer = new byte[8192];
    private readonly System.Threading.Channels.Channel<(string Event, JsonNode? Body)> _events =
        System.Threading.Channels.Channel.CreateUnbounded<(string, JsonNode?)>(
            new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true });

    private int _bufferOffset;
    private int _bufferLength;
    private int _sequence;
    private int _closed;
    private int _activeRequests;
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _readLoop;
    private Task? _eventLoop;

    public DapClient(Stream input, Stream output)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public event Func<string, JsonNode?, Task>? EventReceived;

    public event Action? Closed;

    public void Start()
    {
        _readLoop = Task.Run(ReadLoopAsync);
        _eventLoop = Task.Run(EventLoopAsync);
    }
}
