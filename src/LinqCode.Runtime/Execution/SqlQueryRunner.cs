using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Diagnostics.Redaction;

namespace LinqCode.Runtime.Execution;

/// <summary>纯 SQL 执行：每个结果集写一个网格块，文本与 HTML 同步生成供 CLI/无 WebView 降级使用。</summary>
public sealed class SqlQueryRunner
{
    private readonly IQueryConnectionFactory _connectionFactory;
    private readonly FormatOptions _formatOptions;

    public SqlQueryRunner(IQueryConnectionFactory connectionFactory, FormatOptions? formatOptions = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
        _formatOptions = formatOptions ?? FormatOptions.Default;
    }

    public async Task<QueryExecutionSummary> ExecuteAsync(
        string queryId,
        string sql,
        QueryConnection connection,
        IResultSink sink,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sink);

        var stopwatch = Stopwatch.StartNew();
        await sink.WriteStatusAsync(new QueryStatusInfo(queryId, QueryStatus.Running, null, 0), cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (string.IsNullOrWhiteSpace(sql))
            {
                throw new InvalidOperationException("SQL 查询为空。");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await using var db = _connectionFactory.Create(connection);
            await db.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using var command = db.CreateCommand();
            command.CommandText = sql;

            using var registration = cancellationToken.Register(() => CancelCommand(command));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            var sequence = 0L;
            var setIndex = 0;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                setIndex++;
                var title = string.Create(CultureInfo.InvariantCulture, $"Result {setIndex}");

                if (reader.FieldCount == 0)
                {
                    var affected = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{reader.RecordsAffected} row(s) affected.");
                    await WriteChunkAsync(
                            sink,
                            new ResultChunk(
                                queryId,
                                ++sequence,
                                ResultPayloadKind.Text,
                                title,
                                affected,
                                null,
                                null,
                                DateTimeOffset.Now))
                        .ConfigureAwait(false);
                    continue;
                }

                var result = await ReadResultSetAsync(reader, _formatOptions.MaxRows, cancellationToken)
                    .ConfigureAwait(false);
                var grid = new GridPayload(result.Columns, result.Rows, result.Truncated ? null : result.Rows.Count);
                // 图形界面直接用 Grid 载荷渲染：文本与 HTML 两遍全表编码只是白算。
                // 总开关为 false 时不生成对应副本；CLI 与 --html 导出仍走默认的 true。
                var text = _formatOptions.EmitPlainText ? BuildText(result) : null;
                var html = _formatOptions.EmitGridHtml ? BuildHtml(result) : null;
                await WriteChunkAsync(
                        sink,
                        new ResultChunk(
                            queryId,
                            ++sequence,
                            ResultPayloadKind.Grid,
                            title,
                            text,
                            html,
                            null,
                            DateTimeOffset.Now,
                            grid))
                    .ConfigureAwait(false);
            }
            while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

            stopwatch.Stop();
            var summary = new QueryExecutionSummary(QueryStatus.Completed, stopwatch.Elapsed);
            await sink.WriteStatusAsync(
                    new QueryStatusInfo(queryId, summary.Status, null, (long)summary.Elapsed.TotalMilliseconds),
                    CancellationToken.None)
                .ConfigureAwait(false);
            return summary;
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            var cancelled = new QueryExecutionSummary(QueryStatus.Cancelled, stopwatch.Elapsed);
            await sink.WriteStatusAsync(
                    new QueryStatusInfo(queryId, cancelled.Status, null, (long)cancelled.Elapsed.TotalMilliseconds),
                    CancellationToken.None)
                .ConfigureAwait(false);
            return cancelled;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            var message = Redactor.Redact(ex.Message);
            var payload = new ErrorPayload(
                "DB.QUERY_FAILED",
                "Error.QueryFailed",
                message,
                Redactor.Redact(ex.ToString()),
                ex.GetType().FullName);
            await sink.WriteAsync(
                    new ResultChunk(queryId, 1, ResultPayloadKind.Error, null, message, null, payload, DateTimeOffset.Now),
                    CancellationToken.None)
                .ConfigureAwait(false);
            var failed = new QueryExecutionSummary(
                QueryStatus.Failed,
                stopwatch.Elapsed,
                Abstractions.Errors.ErrorDescriptor.Create("DB.QUERY_FAILED", "Error.QueryFailed", message));
            await sink.WriteStatusAsync(
                    new QueryStatusInfo(queryId, failed.Status, message, (long)failed.Elapsed.TotalMilliseconds),
                    CancellationToken.None)
                .ConfigureAwait(false);
            return failed;
        }
    }

    private static void CancelCommand(DbCommand command)
    {
        try
        {
            command.Cancel();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // 提供程序不支持取消；会话层会在硬超时后终止。
        }
    }

    private static async Task<ResultSet> ReadResultSetAsync(
        DbDataReader reader,
        int maxRows,
        CancellationToken cancellationToken)
    {
        var columns = new string[reader.FieldCount];
        for (var index = 0; index < columns.Length; index++)
        {
            columns[index] = reader.GetName(index);
        }

        var rows = new List<IReadOnlyList<string?>>(Math.Min(maxRows, 256));
        var truncated = false;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count >= maxRows)
            {
                truncated = true;
                break;
            }

            var cells = new string?[columns.Length];
            for (var index = 0; index < cells.Length; index++)
            {
                cells[index] = FormatCell(reader.IsDBNull(index) ? null : reader.GetValue(index));
            }

            rows.Add(cells);
        }

        return new ResultSet(columns, rows, truncated);
    }

    private static Task WriteChunkAsync(IResultSink sink, ResultChunk chunk) =>
        sink.WriteAsync(chunk, CancellationToken.None);

    private static string BuildText(ResultSet result)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join('\t', result.Columns.Select(Sanitize)));
        foreach (var row in result.Rows)
        {
            builder.AppendLine(string.Join('\t', row.Select(cell => Sanitize(cell ?? string.Empty))));
        }

        if (result.Truncated)
        {
            builder.AppendLine("(truncated)");
        }

        return builder.ToString();
    }

    private static string BuildHtml(ResultSet result)
    {
        var builder = new StringBuilder();
        builder.Append("<table class=\"lp-table\"><thead><tr>");
        foreach (var column in result.Columns)
        {
            builder.Append("<th>").Append(WebUtility.HtmlEncode(column)).Append("</th>");
        }

        builder.Append("</tr></thead><tbody>");
        foreach (var row in result.Rows)
        {
            builder.Append("<tr>");
            foreach (var cell in row)
            {
                builder.Append("<td>").Append(WebUtility.HtmlEncode(cell ?? "NULL")).Append("</td>");
            }

            builder.Append("</tr>");
        }

        builder.Append("</tbody></table>");
        if (result.Truncated)
        {
            builder.Append("<div class=\"lp-note\">(truncated)</div>");
        }

        return builder.ToString();
    }

    private static string? FormatCell(object? value) => value switch
    {
        null => null,
        string text => text,
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        byte[] bytes => "0x" + Convert.ToHexString(bytes),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static string Sanitize(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private sealed record ResultSet(
        IReadOnlyList<string> Columns,
        IReadOnlyList<IReadOnlyList<string?>> Rows,
        bool Truncated);
}
