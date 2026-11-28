using System.Globalization;
using System.Text.Json;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Execution;

namespace LinqCode.Host;

/// <summary>由 netcoredbg 启动的调试宿主：执行编译产物并把结果按文本写入 stdout（DAP output 事件）。</summary>
internal static class DebugRunCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<int> RunAsync(string requestPath)
    {
        DebugRunRequest? request;
        try
        {
            var json = await File.ReadAllTextAsync(requestPath).ConfigureAwait(false);
            request = JsonSerializer.Deserialize<DebugRunRequest>(json, JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            await Console.Error.WriteLineAsync($"读取调试请求失败：{ex.Message}").ConfigureAwait(false);
            return 2;
        }

        if (request is null
            || string.IsNullOrWhiteSpace(request.AssemblyPath)
            || !File.Exists(request.AssemblyPath))
        {
            await Console.Error.WriteLineAsync("调试请求缺少可用的程序集路径。").ConfigureAwait(false);
            return 2;
        }

        var output = Console.Out;
        var queryId = request.QueryId ?? "debug";
        var query = new CompiledQuery(
            queryId,
            request.AssemblyPath,
            request.PdbPath,
            request.EntryTypeName,
            request.EntryMethodName,
            request.IsProgram,
            request.AutoDumpResult,
            Array.Empty<DiagnosticInfo>());

        var result = await QueryExecutor.RunAsync(
                query,
                queryId,
                chunk => WriteChunk(output, chunk),
                FormatOptions.Default,
                CancellationToken.None)
            .ConfigureAwait(false);

        lock (output)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"[调试进程] 结束：{result.Summary.Status}，耗时 {result.Summary.Elapsed.TotalMilliseconds:F0} ms"));
            output.Flush();
        }

        return result.Summary.Status == QueryStatus.Completed ? 0 : 1;
    }

    private static void WriteChunk(TextWriter writer, ResultChunk chunk)
    {
        lock (writer)
        {
            switch (chunk.Kind)
            {
                case ResultPayloadKind.Grid when chunk.Grid is { } grid:
                    WriteGrid(writer, grid);
                    break;
                case ResultPayloadKind.Error when chunk.Error is { } error:
                    writer.WriteLine(error.Message);
                    break;
                default:
                    writer.WriteLine(chunk.Text ?? string.Empty);
                    break;
            }

            writer.Flush();
        }
    }

    private static void WriteGrid(TextWriter writer, GridPayload grid)
    {
        writer.WriteLine(string.Join(" | ", grid.Columns));
        writer.WriteLine(new string('-', 80));
        foreach (var row in grid.Rows)
        {
            writer.WriteLine(string.Join(" | ", row.Select(cell => cell ?? "null")));
        }
    }

    private sealed record DebugRunRequest
    {
        public string? QueryId { get; init; }

        public string? AssemblyPath { get; init; }

        public string? PdbPath { get; init; }

        public string? EntryTypeName { get; init; }

        public string? EntryMethodName { get; init; }

        public bool IsProgram { get; init; }

        public bool AutoDumpResult { get; init; }
    }
}
