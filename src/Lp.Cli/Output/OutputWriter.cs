using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Results;
using Lp.Cli.ArgParsing;

namespace Lp.Cli.Output;

/// <summary>把结果块按 text/json/csv 写到 stdout；信息与错误写 stderr。</summary>
public sealed class OutputWriter : IResultSink
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly OutputFormat _format;
    private readonly bool _showInfo;
    private bool _jsonStarted;
    private bool _jsonEmpty = true;
    private bool _csvHeaderWritten;
    private bool _completed;

    public OutputWriter(TextWriter output, TextWriter error, OutputFormat format, bool showInfo)
    {
        _output = output;
        _error = error;
        _format = format;
        _showInfo = showInfo;
    }

    public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chunk);

        if (chunk.Error is { } error)
        {
            _error.WriteLine(FormatError(error));
        }

        switch (_format)
        {
            case OutputFormat.Json:
                WriteJson(chunk);
                break;
            case OutputFormat.Csv:
                WriteCsv(chunk);
                break;
            default:
                WriteText(chunk);
                break;
        }

        return Task.CompletedTask;
    }

    public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (_showInfo && status.Status is QueryStatus.Completed or QueryStatus.Failed or QueryStatus.Cancelled)
        {
            _error.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "// {0} in {1} ms",
                status.Status,
                status.ElapsedMs));
        }

        return Task.CompletedTask;
    }

    /// <summary>脚本结束或异常后调用，保证 JSON 输出始终是合法文档。</summary>
    public void Complete()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        if (_format != OutputFormat.Json)
        {
            _output.Flush();
            return;
        }

        if (!_jsonStarted)
        {
            _output.Write("[]");
        }
        else
        {
            _output.Write(']');
        }

        _output.WriteLine();
        _output.Flush();
    }

    public static string FormatError(ErrorPayload error) =>
        string.IsNullOrEmpty(error.Code)
            ? error.Message
            : $"[{error.Code}] {error.Message}";

    private void WriteText(ResultChunk chunk)
    {
        var body = chunk.Text ?? chunk.Html;
        if (body is null)
        {
            return;
        }

        if (!string.IsNullOrEmpty(chunk.Title))
        {
            _output.Write(chunk.Title);
            _output.Write(": ");
        }

        _output.WriteLine(body);
    }

    private void WriteJson(ResultChunk chunk)
    {
        if (!_jsonStarted)
        {
            _output.Write('[');
            _jsonStarted = true;
        }

        if (!_jsonEmpty)
        {
            _output.Write(',');
        }

        _jsonEmpty = false;
        var payload = new JsonChunk(
            chunk.QueryId,
            chunk.Sequence,
            chunk.Kind.ToString(),
            chunk.Title,
            chunk.Text,
            chunk.Html,
            chunk.Error is { } error
                ? new JsonError(error.Code, error.MessageKey, error.Message, error.Details, error.ExceptionType, error.StackTrace)
                : null,
            chunk.Grid,
            chunk.Timestamp);
        _output.Write(JsonSerializer.Serialize(payload, JsonOptions));
    }

    private void WriteCsv(ResultChunk chunk)
    {
        if (!_csvHeaderWritten)
        {
            _output.WriteLine("queryId,sequence,kind,title,text,errorCode,errorMessage,timestamp");
            _csvHeaderWritten = true;
        }

        var fields = new[]
        {
            chunk.QueryId,
            chunk.Sequence.ToString(CultureInfo.InvariantCulture),
            chunk.Kind.ToString(),
            chunk.Title,
            chunk.Text ?? chunk.Html ?? string.Empty,            chunk.Error?.Code,
            chunk.Error?.Message,
            chunk.Timestamp.ToString("O", CultureInfo.InvariantCulture),
        };

        _output.WriteLine(string.Join(',', fields.Select(EscapeCsv)));
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var needsQuotes = value.AsSpan().IndexOfAny(",\"\r\n") >= 0;
        if (!needsQuotes)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private sealed record JsonChunk(
        string QueryId,
        long Sequence,
        string Kind,
        string? Title,
        string? Text,
        string? Html,
        JsonError? Error,
        GridPayload? Grid,
        DateTimeOffset Timestamp);

    private sealed record JsonError(
        string Code,
        string MessageKey,
        string Message,
        string? Details,
        string? ExceptionType,
        string? StackTrace);
}
