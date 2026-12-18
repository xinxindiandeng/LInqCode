using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    private static Channel<ResultChunk> CreateChunkChannel() =>
        Channel.CreateUnbounded<ResultChunk>(new UnboundedChannelOptions
        {
            // 单消费者保证「解析/上屏」顺序与入队顺序一致；写者可能有多个（会话事件 + 状态）。
            SingleReader = true,
            SingleWriter = false,
        });

    private static QueryKind? KindFor(string language) => language switch
    {
        "C# Program" => QueryKind.Program,
        "C# Expression" => QueryKind.Expression,
        "SQL" => QueryKind.Sql,
        _ => QueryKind.Statements,
    };

    private void ApplySummary(QueryExecutionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        switch (summary.Status)
        {
            case QueryStatus.Completed:
                StatusText = Loc("Run.Completed", "完成");
                break;
            case QueryStatus.Cancelled:
                StatusText = Loc("Run.Cancelled", "已取消");
                break;
            default:
                StatusText = Loc("Run.Failed", "运行失败");
                HasError = true;
                if (summary.Error is { } error)
                {
                    // ErrorDescriptor 只有本地化键与参数，不带成品文案；这里先给键与代码，等接入本地化再翻译。
                    Add(new ErrorResult(Loc("Results.Error", "错误"), $"{error.MessageKey}（{error.Code}）"));
                }

                break;
        }

        ElapsedText = $"{summary.Elapsed.TotalMilliseconds:F0} ms";
    }

    private void AddDiagnostics(IReadOnlyList<DiagnosticInfo> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity is DiagnosticSeverity.Hidden or DiagnosticSeverity.Info)
            {
                continue;
            }

            Add(new DiagnosticResult(
                diagnostic.Id,
                diagnostic.Message,
                diagnostic.StartLine,
                diagnostic.StartColumn,
                diagnostic.IsError));
        }
    }

    /// <summary>
    /// 一个块可能变成多块：HTML 里既有表格又有说明文字时，拆开才能各自用自己的排版。
    /// </summary>
    private IReadOnlyList<DocumentResult> ToItems(ResultChunk chunk, int nestingLevel)
    {
        var items = ToItemsCore(chunk, nestingLevel);
        // 来源行号在「解析」这一层就盖好：结果泵与折叠重排都走这里，
        // 两边各自补一遍迟早漏掉其中一条路径。
        foreach (var item in items)
        {
            item.SourceLine = chunk.SourceLine;
            if (item is ControlResult controls)
            {
                WireControls(controls);
            }
        }

        return items;
    }

    /// <summary>
    /// 给控件块接上事件通道，并补发 <c>Ready</c>。
    /// </summary>
    /// <remarks>
    /// <c>Ready</c> 是脚本侧 <c>Control.IsReady</c> 的唯一来源。这里在块落到结果区时就发，
    /// 与 WPF 版「JS 渲染完成时发」在时间上不同，但语义一致：从这一刻起控件可以被操作。
    /// </remarks>
    private void WireControls(ControlResult controls)
    {
        controls.Send = SendControlEventAsync;
        foreach (var node in controls.Nodes)
        {
            if (node.ControlId.Length > 0)
            {
                _ = SendControlEventAsync(new ControlEvent(node.ControlId, ControlEventKind.Ready));
            }
        }
    }

    private IReadOnlyList<DocumentResult> ToItemsCore(ResultChunk chunk, int nestingLevel) => chunk.Kind switch
    {
        ResultPayloadKind.Grid when chunk.Grid is { } grid =>
        [
            // TotalRows 为 null 就是「被上限截断，后面还有」——载荷里唯一的截断信号，必须带到界面上。
            GridLayout.Build(TitleOf(chunk), grid.Columns, grid.Rows, grid.TotalRows, grid.TotalRows is null),
        ],
        ResultPayloadKind.Html when !string.IsNullOrWhiteSpace(chunk.Html) =>
            HtmlDumpParser.Parse(chunk.Html, TitleOf(chunk), nestingLevel),
        ResultPayloadKind.Chart when chunk.Chart is { } chart =>
        [
            new ChartResult(TitleOf(chunk), chart),
        ],
        ResultPayloadKind.Error => [new ErrorResult(Loc("Results.Error", "错误"), DescribeError(chunk))],
        _ => [new TextResult(TitleOf(chunk), chunk.Text ?? string.Empty)],
    };

    /// <summary>块标题：<c>Dump("名称")</c> 给的就是名称；没给时按种类给一个通用名。</summary>
    private static string TitleOf(ResultChunk chunk) => string.IsNullOrWhiteSpace(chunk.Title)
        ? chunk.Kind switch
        {
            ResultPayloadKind.Html or ResultPayloadKind.Grid => "Dump",
            ResultPayloadKind.Error => Loc("Results.Error", "错误"),
            ResultPayloadKind.Chart => Loc("Results.Chart", "图表"),
            _ => Loc("Results.Output", "输出"),
        }
        : chunk.Title;

    private static string DescribeError(ResultChunk chunk)
    {
        if (chunk.Error is not { } error)
        {
            return chunk.Text ?? Loc("Results.UnknownError", "未知错误");
        }

        var detail = string.IsNullOrWhiteSpace(error.Details) ? error.Message : $"{error.Message}\n\n{error.Details}";
        return string.IsNullOrWhiteSpace(error.ExceptionType) ? detail : $"{detail}\n\n（{error.ExceptionType}）";
    }

    private void Add(DocumentResult item)
    {
        Results.Add(item);
        RaisePropertyChanged(nameof(HasResults));
        RaisePropertyChanged(nameof(ResultCountText));
        RaiseStalenessChanged();
        ForEachOutput(o => o.OnResultsChanged());
    }

    /// <summary>结果集一变动，「过期」的判定就可能翻转，标签要跟着重画。</summary>
    private void RaiseStalenessChanged()
    {
        RaisePropertyChanged(nameof(IsStale));
        RaisePropertyChanged(nameof(DisplayTitle));
    }

}
