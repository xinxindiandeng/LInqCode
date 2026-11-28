using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using LinqCode.Debugger.Dap;

namespace LinqCode.Debugger.Tests;

/// <summary>内存版 DAP 适配器：按真实 netcoredbg 的消息顺序模拟断点、步进与变量，用于验收调试会话。</summary>
internal sealed class FakeDapAdapter : IDebugAdapterTransport
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Channel<byte[]> _fromClient = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<byte[]> _toClient = Channel.CreateUnbounded<byte[]>();
    private readonly CancellationTokenSource _cts = new();
    private readonly TaskCompletionSource<bool> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<byte> _pending = new();
    private readonly int[] _requestedLines;

    private int _pendingOffset;
    private int _sequence;
    private int _currentLine;
    private int _killed;
    private Task? _loop;

    public FakeDapAdapter(string sourcePath, params int[] breakpointLines)
    {
        SourcePath = sourcePath;
        _requestedLines = breakpointLines;
        _currentLine = breakpointLines.Length > 0 ? breakpointLines[0] : 1;
        Input = new ChannelStream(_toClient.Reader);
        Output = new ChannelStream(null, _fromClient.Writer);
    }

    public string SourcePath { get; }

    public Stream Input { get; }

    public Stream Output { get; }

    public bool HasExited => Volatile.Read(ref _killed) != 0;

    public string StandardError => string.Empty;

    public bool DisconnectReceived { get; private set; }

    public JsonNode? LastSetBreakpointsArguments { get; private set; }

    /// <summary>所有 setBreakpoints 请求的参数，按顺序保存（首停后入口断点会被再次下发覆盖）。</summary>
    public List<JsonNode?> SetBreakpointRequests { get; } = new();

    public JsonNode? LaunchArguments { get; private set; }

    public List<string> Commands { get; } = new();

    /// <summary>
    /// 让 <c>configurationDone</c> 以失败响应返回，用于验证失败信息是否把
    /// 「只有一行 0x80004005」翻译成可执行的下一步。
    /// </summary>
    public string? ConfigurationDoneFailure { get; init; }

    /// <summary>
    /// 收到 <c>continue</c> 后要不要再停一次。设为目标行号即模拟「命中了断点」，
    /// 用于验证运行到光标的临时断点：停住、并入断点列表与否。
    /// </summary>
    public int? StopOnContinueLine { get; set; }

    /// <summary>下一次 <c>continue</c> 后的停下原因记为异常（reason = "exception"）。</summary>
    public bool StopOnContinueIsException { get; set; }

    /// <summary>所有 setExceptionBreakpoints 请求的过滤器数组，按顺序保存。</summary>
    public List<JsonNode?> ExceptionBreakpointRequests { get; } = new();

    /// <summary>异常停下时 <c>exceptionInfo</c> 返回的异常类型；为 null 时该请求回失败。</summary>
    public string? ExceptionId { get; set; }

    /// <summary>异常停下时 <c>exceptionInfo</c> 返回的异常消息。</summary>
    public string? ExceptionDescription { get; set; }

    /// <summary>stopped 事件里附带的 <c>text</c>；真实适配器只在异常停下时填它。</summary>
    public string? StopText { get; set; }

    /// <summary>
    /// <c>initialize</c> 响应里是否声明 <c>supportsGotoTargetsRequest</c>。
    /// 默认 false——真实 netcoredbg 的响应里没有这一项，这正是「设置下一语句」不可用的依据。
    /// </summary>
    public bool SupportsGotoTargets { get; init; }

    /// <summary>
    /// <c>gotoTargets</c> 返回的目标行。为 null 时该请求回 E_NOTIMPL（模拟 netcoredbg）；
    /// 只有 <see cref="SupportsGotoTargets"/> 为 true 且它非 null 时才走成功路径。
    /// </summary>
    public int? GotoTargetLine { get; set; }

    /// <summary>收到的 <c>gotoTargets</c> 参数，用于断言下发的是源码路径 + 行号。</summary>
    public JsonNode? LastGotoTargetsArguments { get; private set; }

    /// <summary>收到的 <c>goto</c> 参数，用于断言 threadId / targetId 是否正确。</summary>
    public JsonNode? LastGotoArguments { get; private set; }

    public void Start() => _loop = Task.Run(() => RunAsync(_cts.Token));

    public void Kill()
    {
        Interlocked.Exchange(ref _killed, 1);
        _cts.Cancel();
        _fromClient.Writer.TryComplete();
        _toClient.Writer.TryComplete();
        _exit.TrySetResult(true);
    }

    public Task WaitForExitAsync(CancellationToken cancellationToken) =>
        _exit.Task.WaitAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        Kill();
        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var message = await ReadMessageAsync(cancellationToken).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                await HandleAsync(message, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ChannelClosedException)
        {
        }
    }

    private async Task HandleAsync(JsonObject request, CancellationToken cancellationToken)
    {
        var command = (string?)request["command"] ?? string.Empty;
        var requestSequence = (int?)request["seq"];
        Commands.Add(command);

        switch (command)
        {
            case "initialize":
                await RespondAsync(requestSequence, command, BuildInitializeBody(), cancellationToken)
                    .ConfigureAwait(false);
                await SendEventAsync("initialized", null, cancellationToken).ConfigureAwait(false);
                break;
            case "launch":
                LaunchArguments = request["arguments"]?.DeepClone();
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                break;
            case "setExceptionBreakpoints":
                ExceptionBreakpointRequests.Add(request["arguments"]?["filters"]?.DeepClone());
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                break;
            case "exceptionInfo":
                if (ExceptionId is null && ExceptionDescription is null)
                {
                    await RespondFailureAsync(
                            requestSequence,
                            command,
                            "Failed command 'exceptionInfo' : 0x80004005",
                            cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

                await RespondAsync(
                        requestSequence,
                        command,
                        new JsonObject
                        {
                            ["exceptionId"] = ExceptionId,
                            ["description"] = ExceptionDescription,
                            ["breakMode"] = "unhandled",
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case "setBreakpoints":
                var arguments = request["arguments"]?.DeepClone();
                SetBreakpointRequests.Add(arguments);
                LastSetBreakpointsArguments = arguments;
                await RespondBreakpointsAsync(requestSequence, cancellationToken).ConfigureAwait(false);
                break;
            case "configurationDone":
                if (ConfigurationDoneFailure is { } failure)
                {
                    await RespondFailureAsync(requestSequence, command, failure, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                await SendStoppedAsync("breakpoint", cancellationToken).ConfigureAwait(false);
                break;
            case "gotoTargets":
                // 真实 netcoredbg 对 gotoTargets / goto 一律回 E_NOTIMPL，这里默认照它模拟。
                LastGotoTargetsArguments = request["arguments"]?.DeepClone();
                if (!SupportsGotoTargets || GotoTargetLine is not { } targetLine)
                {
                    await RespondFailureAsync(
                            requestSequence,
                            command,
                            "Failed command 'gotoTargets' : 0x80004001",
                            cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

                await RespondAsync(
                        requestSequence,
                        command,
                        new JsonObject
                        {
                            ["targets"] = new JsonArray(new JsonObject
                            {
                                ["id"] = 7,
                                ["line"] = targetLine,
                                ["column"] = 1,
                            }),
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case "goto":
                LastGotoArguments = request["arguments"]?.DeepClone();
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                if (GotoTargetLine is { } jumped)
                {
                    _currentLine = jumped;
                    await SendStoppedAsync("goto", cancellationToken).ConfigureAwait(false);
                }

                break;
            case "threads":
                await RespondAsync(
                        requestSequence,
                        command,
                        new JsonObject
                        {
                            ["threads"] = new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "main" }),
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case "stackTrace":
                await RespondAsync(
                        requestSequence,
                        command,
                        new JsonObject
                        {
                            ["stackFrames"] = new JsonArray(new JsonObject
                            {
                                ["id"] = 1,
                                ["name"] = "Main",
                                ["line"] = _currentLine,
                                ["column"] = 1,
                                ["source"] = new JsonObject
                                {
                                    ["name"] = Path.GetFileName(SourcePath),
                                    ["path"] = SourcePath,
                                },
                            }),
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case "scopes":
                await RespondAsync(
                        requestSequence,
                        command,
                        new JsonObject
                        {
                            ["scopes"] = new JsonArray(new JsonObject
                            {
                                ["name"] = "Locals",
                                ["variablesReference"] = 10,
                                ["expensive"] = false,
                            }),
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case "variables":
                await RespondVariablesAsync(request, requestSequence, command, cancellationToken)
                    .ConfigureAwait(false);
                break;
            case "continue":
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                await SendContinuedAsync(cancellationToken).ConfigureAwait(false);
                if (StopOnContinueLine is { } stopLine)
                {
                    StopOnContinueLine = null;
                    _currentLine = stopLine;
                    await SendStoppedAsync(
                            StopOnContinueIsException ? "exception" : "breakpoint",
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                break;
            case "next":
            case "stepIn":
            case "stepOut":
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                _currentLine = Math.Max(1, _currentLine + 1);
                await SendContinuedAsync(cancellationToken).ConfigureAwait(false);
                await SendStoppedAsync("step", cancellationToken).ConfigureAwait(false);
                break;
            case "pause":
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                await SendStoppedAsync("pause", cancellationToken).ConfigureAwait(false);
                break;
            case "disconnect":
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                DisconnectReceived = true;
                _exit.TrySetResult(true);
                break;
            default:
                await RespondAsync(requestSequence, command, null, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private JsonObject BuildInitializeBody()
    {
        var body = new JsonObject
        {
            ["supportsConfigurationDoneRequest"] = true,
            ["supportsEvaluateForHovers"] = true,
        };
        if (SupportsGotoTargets)
        {
            body["supportsGotoTargetsRequest"] = true;
        }

        return body;
    }

    private Task RespondBreakpointsAsync(int? requestSequence, CancellationToken cancellationToken)
    {
        var breakpoints = new JsonArray();
        if (LastSetBreakpointsArguments?["breakpoints"] is JsonArray requested)
        {
            foreach (var item in requested)
            {
                breakpoints.Add(new JsonObject
                {
                    ["verified"] = true,
                    ["line"] = (int?)item?["line"] ?? 1,
                });
            }
        }

        return RespondAsync(
            requestSequence,
            "setBreakpoints",
            new JsonObject { ["breakpoints"] = breakpoints },
            cancellationToken);
    }

    private Task RespondVariablesAsync(
        JsonObject request,
        int? requestSequence,
        string command,
        CancellationToken cancellationToken)
    {
        var reference = (int?)request["arguments"]?["variablesReference"] ?? 0;
        JsonArray variables;
        if (reference == 10)
        {
            variables = new JsonArray(
                new JsonObject
                {
                    ["name"] = "numbers",
                    ["value"] = "List<int> (3)",
                    ["type"] = "System.Collections.Generic.List<int>",
                    ["variablesReference"] = 11,
                },
                new JsonObject
                {
                    ["name"] = "count",
                    ["value"] = "3",
                    ["type"] = "int",
                    ["variablesReference"] = 0,
                });
        }
        else
        {
            variables = new JsonArray();
            for (var index = 0; index < 3; index++)
            {
                variables.Add(new JsonObject
                {
                    ["name"] = $"[{index}]",
                    ["value"] = index.ToString(CultureInfo.InvariantCulture),
                    ["type"] = "int",
                    ["variablesReference"] = 0,
                });
            }
        }

        return RespondAsync(
            requestSequence,
            command,
            new JsonObject { ["variables"] = variables },
            cancellationToken);
    }

    private Task RespondAsync(
        int? requestSequence,
        string command,
        JsonNode? body,
        CancellationToken cancellationToken)
    {
        var response = new JsonObject
        {
            ["seq"] = ++_sequence,
            ["type"] = "response",
            ["request_seq"] = requestSequence,
            ["success"] = true,
            ["command"] = command,
        };
        if (body is not null)
        {
            response["body"] = body;
        }

        return WriteAsync(response, cancellationToken);
    }

    private Task RespondFailureAsync(
        int? requestSequence,
        string command,
        string message,
        CancellationToken cancellationToken)
    {
        var response = new JsonObject
        {
            ["seq"] = ++_sequence,
            ["type"] = "response",
            ["request_seq"] = requestSequence,
            ["success"] = false,
            ["command"] = command,
            ["message"] = message,
        };

        return WriteAsync(response, cancellationToken);
    }

    private Task SendContinuedAsync(CancellationToken cancellationToken) =>
        SendEventAsync(
            "continued",
            new JsonObject { ["threadId"] = 1, ["allThreadsContinued"] = true },
            cancellationToken);

    private Task SendStoppedAsync(string reason, CancellationToken cancellationToken) =>
        SendEventAsync(
            "stopped",
            CreateStoppedBody(reason),
            cancellationToken);

    private JsonObject CreateStoppedBody(string reason)
    {
        var body = new JsonObject
        {
            ["reason"] = reason,
            ["threadId"] = 1,
            ["allThreadsStopped"] = true,
        };
        if (StopText is { } text)
        {
            body["text"] = text;
        }

        return body;
    }

    private Task SendEventAsync(string name, JsonNode? body, CancellationToken cancellationToken)
    {
        var message = new JsonObject
        {
            ["seq"] = ++_sequence,
            ["type"] = "event",
            ["event"] = name,
        };
        if (body is not null)
        {
            message["body"] = body;
        }

        return WriteAsync(message, cancellationToken);
    }

    private Task WriteAsync(JsonNode message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = Utf8.GetBytes(message.ToJsonString());
        var header = Encoding.ASCII.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n\r\n"));
        _toClient.Writer.TryWrite(header);
        _toClient.Writer.TryWrite(body);
        return Task.CompletedTask;
    }

    private async Task<JsonObject?> ReadMessageAsync(CancellationToken cancellationToken)
    {
        var line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (line is null)
        {
            return null;
        }

        var length = -1;
        while (line.Length > 0)
        {
            const string prefix = "Content-Length:";
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                length = int.Parse(line[prefix.Length..].Trim(), CultureInfo.InvariantCulture);
            }

            line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                return null;
            }
        }

        if (length <= 0)
        {
            return null;
        }

        var body = new byte[length];
        for (var index = 0; index < length; index++)
        {
            var value = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
            if (value is null)
            {
                return null;
            }

            body[index] = value.Value;
        }

        return JsonNode.Parse(body) as JsonObject;
    }

    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        var builder = new StringBuilder(64);
        while (true)
        {
            var value = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
            if (value is null)
            {
                return builder.Length == 0 ? null : builder.ToString();
            }

            if (value == '\n')
            {
                if (builder.Length > 0 && builder[^1] == '\r')
                {
                    builder.Length--;
                }

                return builder.ToString();
            }

            builder.Append((char)value.Value);
        }
    }

    private async Task<byte?> ReadByteAsync(CancellationToken cancellationToken)
    {
        if (_pendingOffset >= _pending.Count)
        {
            _pending.Clear();
            _pendingOffset = 0;
            var chunk = await _fromClient.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            _pending.AddRange(chunk);
            if (_pending.Count == 0)
            {
                return null;
            }
        }

        return _pending[_pendingOffset++];
    }
}

internal sealed class ChannelStream : Stream
{
    private readonly ChannelReader<byte[]>? _reader;
    private readonly ChannelWriter<byte[]>? _writer;
    private byte[]? _current;
    private int _offset;

    public ChannelStream(ChannelReader<byte[]>? reader, ChannelWriter<byte[]>? writer = null)
    {
        _reader = reader;
        _writer = writer;
    }

    public override bool CanRead => _reader is not null;

    public override bool CanSeek => false;

    public override bool CanWrite => _writer is not null;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_reader is null)
        {
            throw new NotSupportedException();
        }

        if (_current is null || _offset >= _current.Length)
        {
            try
            {
                _current = await _reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                return 0;
            }

            _offset = 0;
        }

        var count = Math.Min(buffer.Length, _current.Length - _offset);
        _current.AsSpan(_offset, count).CopyTo(buffer.Span);
        _offset += count;
        return count;
    }

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_writer is null)
        {
            throw new NotSupportedException();
        }

        _writer.TryWrite(buffer.ToArray());
        return ValueTask.CompletedTask;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
