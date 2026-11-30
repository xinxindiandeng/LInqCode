using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Services.Ai;

/// <summary>复用壳层的运行编排执行当前标签，并把结果块压成一段可读摘要。</summary>
public sealed class ArcAiScriptRunner : IAiScriptRunner
{
    private const int MaxOutputChars = 8_000;

    private readonly Func<ArcDocument?> _current;
    private readonly Action<Action> _post;

    public ArcAiScriptRunner(Func<ArcDocument?> current, Action<Action>? post = null)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _post = post ?? (action => action());
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public Task<AiScriptRunResult> RunAsync(CancellationToken cancellationToken)
    {
        var document = _current();
        if (document is null)
        {
            return Task.FromResult(new AiScriptRunResult(false, Loc("Ai.NoOpenScript", "当前没有打开的脚本。")));
        }

        var completed = new TaskCompletionSource<AiScriptRunResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _post(async () =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await document.RunAsync().ConfigureAwait(true);
                var output = Summarize(document);
                completed.SetResult(document.HasError
                    ? new AiScriptRunResult(false, output, AiErrorCodes.ToolFailed)
                    : new AiScriptRunResult(true, output));
            }
            catch (OperationCanceledException)
            {
                completed.SetResult(new AiScriptRunResult(
                    false,
                    Loc("Ai.RunCancelled", "运行已取消。"),
                    AiErrorCodes.Cancelled));
            }
            catch (Exception exception)
            {
                completed.SetResult(new AiScriptRunResult(
                    false,
                    exception.Message,
                    AiErrorCodes.ToolFailed));
            }
        });
        return completed.Task;
    }

    private static string Summarize(ArcDocument document)
    {
        if (document.Results.Count == 0)
        {
            return $"{document.StatusText}{Loc("Ai.NoOutput", "（无输出）")}";
        }

        var text = new StringBuilder();
        text.Append(document.StatusText).Append(' ').AppendLine(document.ElapsedText);
        foreach (var result in document.Results)
        {
            switch (result)
            {
                case TextResult plain:
                    text.Append('[').Append(plain.Title).AppendLine("]");
                    text.AppendLine(plain.Text);
                    break;
                case GridResult grid:
                    text.Append('[').Append(grid.Title).Append("] ").AppendLine(grid.RowCountText);
                    text.AppendLine(string.Join('\t', grid.Columns.Select(column => column.Header)));
                    foreach (var row in grid.Rows.Take(20))
                    {
                        text.AppendLine(string.Join('\t', row.Cells.Select(cell => cell.Text)));
                    }

                    if (grid.Rows.Count > 20)
                    {
                        text.AppendLine("…");
                    }

                    break;
                case ErrorResult error:
                    text.Append('[').Append(error.Title).Append("] ").AppendLine(error.Message);
                    break;
                case DiagnosticResult diagnostic:
                    text.Append(diagnostic.Title).Append(' ').Append(diagnostic.Location)
                        .Append(' ').AppendLine(diagnostic.Message);
                    break;
                default:
                    text.AppendLine(result.Title);
                    break;
            }
        }

        var summary = text.ToString();
        return summary.Length <= MaxOutputChars
            ? summary
            : summary[..MaxOutputChars] + "\n" + Loc("Ai.Truncated", "…（已截断）");
    }
}
