using Lp.Abstractions.Execution;
using Lp.Abstractions.Results;
using Lp.Core.Results;

namespace Lp.Runtime.Results;

/// <summary>查询内的输出汇聚点：Dump 与控制台都写入同一条有序流。</summary>
public sealed class ResultsWriter
{
    private static readonly AsyncLocal<ResultsWriter?> Ambient = new();

    private readonly Action<ResultChunk> _emit;
    private readonly HtmlResultsFormatter _html = new();
    private readonly TextResultsFormatter _text = new();
    private readonly ObjectNodeBuilder _builder = new();
    private long _sequence;
    private int _emitted;
    private int _limitNotified;

    public ResultsWriter(string queryId, Action<ResultChunk> emit, FormatOptions? formatOptions = null)
    {
        QueryId = queryId;
        _emit = emit;
        FormatOptions = formatOptions ?? FormatOptions.Default;
        Limits = new BuildOptions
        {
            MaxDepth = FormatOptions.MaxDepth,
            MaxElements = FormatOptions.MaxElements,
            MaxStringLength = FormatOptions.MaxStringLength,
        };
    }

    public static ResultsWriter? Current
    {
        get => Ambient.Value;
        set => Ambient.Value = value;
    }

    public string QueryId { get; }

    public FormatOptions FormatOptions { get; }

    public BuildOptions Limits { get; }

    public void WriteObject(object? value, string? title = null, int? maxDepth = null)
    {
        if (value is null)
        {
            WriteScalar("null", title);
            return;
        }

        var limits = maxDepth is { } depth
            ? Limits with { MaxDepth = Math.Max(depth, 0) }
            : Limits;
        var node = _builder.Build(value, limits);
        var html = _html.Format(node, FormatOptions);
        if (!string.IsNullOrEmpty(title))
        {
            html = "<div class=\"lp-title\">" + System.Net.WebUtility.HtmlEncode(title) + "</div>" + html;
        }

        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            ResultPayloadKind.Html,
            title,
            _text.Format(node, FormatOptions),
            html,
            null,
            DateTimeOffset.Now));
    }

    public void WriteText(string text, string? title = null)
    {
        if (text.Length == 0)
        {
            return;
        }

        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            ResultPayloadKind.Text,
            title,
            text,
            null,
            null,
            DateTimeOffset.Now));
    }

    /// <summary>把查询期间真正执行的 SQL 文本送到结果页签的 SQL 面板。</summary>
    public void WriteSql(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return;
        }

        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            ResultPayloadKind.Sql,
            null,
            sql,
            null,
            null,
            DateTimeOffset.Now));
    }

    public void WriteError(ErrorPayload error)
    {
        ArgumentNullException.ThrowIfNull(error);
        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            ResultPayloadKind.Error,
            null,
            error.Message,
            null,
            error,
            DateTimeOffset.Now));
    }

    private void WriteScalar(string text, string? title) =>
        WriteText(text, title);

    private void Emit(ResultChunk chunk)
    {
        if (Interlocked.Increment(ref _emitted) <= FormatOptions.MaxChunks)
        {
            _emit(chunk);
            return;
        }

        // 只发一条截断提示，避免脚本死循环输出把宿主/UI 内存打爆。
        if (Interlocked.Exchange(ref _limitNotified, 1) == 0)
        {
            _emit(new ResultChunk(
                QueryId,
                Interlocked.Increment(ref _sequence),
                ResultPayloadKind.Text,
                null,
                $"[输出过多，仅保留前 {FormatOptions.MaxChunks} 条]",
                null,
                null,
                DateTimeOffset.Now));
        }
    }
}
