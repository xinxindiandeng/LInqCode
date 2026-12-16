using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Cli.ArgParsing;
using LinqCode.Core.Charts;

namespace LinqCode.Cli.Output;

/// <summary>把结果块按 text/json/csv 写到 stdout；信息与错误写 stderr。</summary>
public sealed class OutputWriter : IResultSink
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        // 图表类型写成 "Line"/"Bar" 而不是 0/1：这份 JSON 既是机器读也是人看的，
        // 数字枚举在命令行里要另查一遍才认得出是哪张图。
        Converters = { new JsonStringEnumConverter() },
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
        // 错误在 WriteAsync 里已经写进 stderr；text 模式不再把同一句话重复到 stdout。
        if (chunk.Error is not null)
        {
            return;
        }

        // 图表在终端里没有像素可渲染：用一行摘要交代「画了什么」，
        // 否则 Chart() 在 LPRun 下会静默消失（Text 与 Html 都是 null）。
        if (chunk.Kind == ResultPayloadKind.Chart && chunk.Chart is { } chart)
        {
            if (!string.IsNullOrEmpty(chunk.Title))
            {
                _output.Write(chunk.Title);
                _output.Write(": ");
            }

            // 双轴图要交代「几条读右轴」：光看「2 个系列」读不出两条线的刻度不是同一根。
            var secondary = chart.Series.Count(series => series.OnSecondaryAxis);
            var axisNote = secondary > 0
                ? string.Create(CultureInfo.InvariantCulture, $"（{secondary} 个读右轴）")
                : string.Empty;
            _output.Write(string.Create(
                CultureInfo.InvariantCulture,
                $"[图表] {chart.Kind}，{chart.Series.Count} 个系列{axisNote}，{chart.Categories.Count} 个分类"));
            _output.WriteLine();
            return;
        }

        // 兜底：块若只带了 HTML（第三方 sink、旧路径），终端里也不该把标记原样打出来。
        var body = chunk.Text
            ?? (chunk.Html is { Length: > 0 } html ? LinqCode.Core.Text.HtmlToText.Convert(html) : null);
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
        var hasError = chunk.Error is not null;
        var payload = new JsonChunk(
            chunk.QueryId,
            chunk.Sequence,
            chunk.Kind.ToString(),
            chunk.Title,
            hasError ? ScrubPath(chunk.Text) : chunk.Text,
            hasError ? ScrubPath(chunk.Html) : chunk.Html,
            chunk.Error is { } error
                // stdout 是给程序消费的：消息与栈里的本机绝对路径折叠成文件名，
                // 否则一份 JSON 会带上目录结构与用户名（日志通道另有 Redactor 兜密钥）。
                ? new JsonError(
                    error.Code,
                    error.MessageKey,
                    PathScrubber.Scrub(error.Message),
                    ScrubPath(error.Details),
                    error.ExceptionType,
                    ScrubPath(error.StackTrace))
                : null,
            chunk.Grid,
            chunk.Timestamp,
            chunk.Chart);
        _output.Write(JsonSerializer.Serialize(payload, JsonOptions));
    }

    private void WriteCsv(ResultChunk chunk)
    {
        if (!_csvHeaderWritten)
        {
            _output.WriteLine("queryId,sequence,kind,title,text,errorCode,errorMessage,timestamp");
            _csvHeaderWritten = true;
        }

        var hasError = chunk.Error is not null;
        var body = chunk.Text ?? chunk.Html
            ?? (chunk.Grid is { } grid ? JsonSerializer.Serialize(grid, JsonOptions) : null);
        if (hasError && body is not null)
        {
            body = PathScrubber.Scrub(body);
        }

        var fields = new[]
        {
            chunk.QueryId,
            chunk.Sequence.ToString(CultureInfo.InvariantCulture),
            chunk.Kind.ToString(),
            chunk.Title,
            // 表格块的 text/html 可能都没生成（GUI 向的格式选项）；CSV 是块级 schema，
            // 不能为此多出几行，把网格载荷按 JSON 塞进 text 列，消费方仍有数据可读。
            body ?? string.Empty,
            chunk.Error?.Code,
            hasError ? ScrubPath(chunk.Error?.Message) : chunk.Error?.Message,
            chunk.Timestamp.ToString("O", CultureInfo.InvariantCulture),
        };

        _output.WriteLine(string.Join(',', fields.Select(Csv.Field)));
    }

    private static string? ScrubPath(string? value) =>
        value is null ? null : PathScrubber.Scrub(value);

    /// <summary>
    /// JSON 里的一块结果。
    /// </summary>
    /// <remarks>
    /// <see cref="Chart"/> 也要带上：图表块的 <c>text</c>/<c>html</c> 都是 null，
    /// 不带图数据就等于「JSON 模式下 <c>Chart()</c> 只剩一个 kind」，拿不到任何数值。
    /// </remarks>
    private sealed record JsonChunk(
        string QueryId,
        long Sequence,
        string Kind,
        string? Title,
        string? Text,
        string? Html,
        JsonError? Error,
        GridPayload? Grid,
        DateTimeOffset Timestamp,
        ChartSpec? Chart);

    private sealed record JsonError(
        string Code,
        string MessageKey,
        string Message,
        string? Details,
        string? ExceptionType,
        string? StackTrace);
}
