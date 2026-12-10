using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Localization;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    private static string BuildFallbackText(IReadOnlyList<ResultChunk> chunks)
    {
        var builder = new StringBuilder();
        foreach (var chunk in chunks)
        {
            // 【为什么 HTML 也要抽文本】WPF 结果区默认把对象图渲染成 HTML（没有 Text 字段），
            // 只在 WebView2 里才看得见。浏览器进程一崩，降级文本就是空字符串 ——
            // 用户看到的结果区一片空白，而这恰恰发生在「最需要看到结果」的时候。
            var line = chunk.Text
                ?? (chunk.Html is { Length: > 0 } html ? ToPlainText(html) : null)
                ?? chunk.Error?.Message
                ?? string.Empty;
            var remaining = FallbackTextLimit - builder.Length;
            if (remaining <= 0)
            {
                builder.AppendLine("[输出过多，已截断]");
                break;
            }

            if (line.Length > remaining)
            {
                builder.Append(line.AsSpan(0, remaining)).AppendLine("…");
                break;
            }

            builder.AppendLine(line);
        }

        return builder.ToString();
    }

    /// <summary>把自产的结果 HTML 压成可读文本（降级展示用，不求版式只求内容）。</summary>
    internal static string ToPlainText(string html)
    {
        // 用正则而不是 XML 解析：结果 HTML 里有 <br>、实体、内联 SVG，
        // 严格解析器会因为一处不合法直接抛，而这里的目标是「尽力给点东西看」。
        var text = System.Text.RegularExpressions.Regex.Replace(
            html,
            "<(script|style)[^>]*>.*?</\\1>",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.Singleline
            | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            "<br\\s*/?>|</(div|p|tr|li|h[1-6])>",
            "\n",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = System.Text.RegularExpressions.Regex.Replace(text, "[ \\t]+", " ");

        // 逐行收边并丢掉空行：标签之间的换行会带出「行首/行尾一个空格」，
        // 不处理的话表格行会显示成「Ada 」「 Linus」这种对齐漂移的样子。
        var lines = text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0);
        return string.Join('\n', lines);
    }

    private string BuildHtml(IReadOnlyList<ResultChunk> chunks)
    {
        EnsureNestingCache(chunks);
        return BuildDocument(
            chunks,
            ThemeManager.IsDark,
            IsRunning,
            _chartStates,
            nestingLevel: NestingLevel,
            nestedHtml: _nestingCache);
    }

    /// <summary>当前结果区的整页 HTML：与 WebView 里正在显示的是同一份文档。</summary>
    public string BuildCurrentHtml() => BuildHtml(CurrentChunks());

    /// <summary>纯文本形态的当前结果（剪贴板的文本兜底，也是 HTML 不可用时的降级内容）。</summary>
    public string BuildCurrentText() => BuildFallbackText(CurrentChunks());

    /// <summary>
    /// 把当前结果复制成富文本：<c>HTML Format</c> 给 Word/邮件，纯文本兜底给记事本。
    /// </summary>
    public void CopyHtmlToClipboard()
    {
        var chunks = CurrentChunks();
        var data = new DataObject();
        data.SetData(DataFormats.Html, ClipboardHtml.WrapCfHtml(BuildHtml(chunks)));
        data.SetData(DataFormats.UnicodeText, BuildFallbackText(chunks));
        Clipboard.SetDataObject(data, true);
    }

    /// <summary>
    /// 把一批结果块渲染成喂给 WebView2 的那份 HTML（含图表交互脚本）。
    /// </summary>
    /// <remarks>
    /// 【为什么是静态】验收要交出一份「WPF 结果区真正显示的文档」给人用浏览器打开目检 ——
    /// WebView2 没有整页导出 API，能拿出来的原件只有这个字符串。实例方法只负责把
    /// 主题、运行中标记、图表交互状态传进来。
    /// <para>
    /// 三个参数都不能从环境推断：主题跟着用户设置走、运行中标记跟着执行状态走，
    /// 验收落盘时三者都得钉死，否则同一份证据在两台机器上是三种样子。
    /// </para>
    /// </remarks>
    /// <param name="chunks">要渲染的结果块。</param>
    /// <param name="dark">true 用深色配色。</param>
    /// <param name="running">没有结果时显示「正在运行」而不是「暂无结果」。</param>
    /// <param name="chartStates">每张图的交互状态；<b>会被清空后按图表块重新填</b>。</param>
    /// <param name="initialStates">
    /// 按图表块序号指定的初始交互状态；null 表示一律回到原始视图（正常的重建语义）。
    /// 只有「同一批结果的再现」（验收落盘、导出一份带隐藏状态的样张）才需要传它 ——
    /// 换结果时故意保留上次藏了哪条线，会让新数据的一条线无故消失。
    /// </param>
    /// <param name="nestingLevel">
    /// 嵌套折叠层级（<see cref="ResultNesting.ShowAll"/> 表示原样）。折叠走内核 <see cref="ResultNesting"/>，
    /// 与 Arc 端拿到的输出逐字节一致 —— 两端不会出现「一边折了、一边没折」。
    /// </param>
    /// <param name="nestedHtml">
    /// 已经折好的块（按引用索引）。传了就逐块命缓存，不再每块重新解析 XML：
    /// 流式重建每 60ms 一次，这个差异在大结果上是「能用」与「卡死」的区别。
    /// </param>
    internal static string BuildDocument(
        IReadOnlyList<ResultChunk> chunks,
        bool dark,
        bool running,
        IList<ChartViewState> chartStates,
        IReadOnlyList<ChartViewState>? initialStates = null,
        int nestingLevel = ResultNesting.ShowAll,
        IReadOnlyDictionary<ResultChunk, string>? nestedHtml = null)
    {
        var theme = dark ? "dark" : "light";

        var builder = new StringBuilder(4096);
        builder.Append($$"""
            <!DOCTYPE html><html data-theme="{{theme}}"><head><meta charset="utf-8" />
            <style>
            :root{color-scheme:light;--lp-bg:#ffffff;--lp-fg:#1f1f1f;--lp-border:#e3e3e3;
              --lp-header:#f3f3f3;--lp-alt:#f7f7f7;--lp-key:#0b6dbd;--lp-string:#a31515;
              --lp-number:#098658;--lp-muted:#6e6e6e;--lp-note:#af00db;--lp-console:#1f1f1f;
              --lp-error-bg:#fde7e9;--lp-error:#c42b1c;}
            :root[data-theme="dark"]{color-scheme:dark;--lp-bg:#1e1e1e;--lp-fg:#d4d4d4;
              --lp-border:#3f3f46;--lp-header:#2d2d30;--lp-alt:#252526;--lp-key:#4ec9b0;
              --lp-string:#ce9178;--lp-number:#b5cea8;--lp-muted:#808080;--lp-note:#c586c0;
              --lp-console:#cccccc;--lp-error-bg:#442726;--lp-error:#f14c4c;}
            html,body{margin:0;padding:0;background:var(--lp-bg);color:var(--lp-fg);
              font-family:"Segoe UI","Microsoft YaHei UI",sans-serif;font-size:13px;}
            .linqcode-results{padding:12px 16px;}
            .lp-dump{margin:0 0 14px 0;}
            .lp-title{font-weight:600;color:var(--lp-key);margin:4px 0 6px 0;}
            table.lp-table{border-collapse:collapse;margin:2px 0 8px 0;min-width:180px;}
            table.lp-table th{background:var(--lp-header);text-align:left;font-weight:600;
              border:1px solid var(--lp-border);padding:4px 10px;}
            table.lp-table td{border:1px solid var(--lp-border);padding:3px 10px;vertical-align:top;}
            table.lp-table tr:nth-child(even) td{background:var(--lp-alt);}
            .lp-key{color:var(--lp-key);padding-right:8px;white-space:nowrap;}
            .lp-string{color:var(--lp-string);} .lp-number{color:var(--lp-number);}
            .lp-null{color:var(--lp-muted);font-style:italic;}
            .lp-type{color:var(--lp-muted);font-size:11px;} .lp-note{color:var(--lp-note);font-size:11px;}
            .lp-collapsed{color:var(--lp-muted);font-style:italic;border-bottom:1px dotted currentColor;}
            .lp-exception{background:var(--lp-error-bg);border-left:3px solid var(--lp-error);padding:8px 12px;margin:0 0 12px 0;}
            .lp-exception .lp-ex-type{color:var(--lp-error);font-weight:600;}
            .lp-exception pre{white-space:pre-wrap;margin:6px 0 0 0;font-family:Consolas,monospace;font-size:12px;}
            pre.lp-console{white-space:pre-wrap;margin:0 0 8px 0;color:var(--lp-console);font-family:Consolas,monospace;font-size:12px;}
            .lp-empty{color:var(--lp-muted);text-align:center;margin-top:28px;}
            .lp-chart{margin:0 0 14px 0;max-width:760px;}
            .lp-control{margin:2px 0;}
            .lp-checkbox{display:inline-flex;align-items:center;gap:4px;}
            .lp-textbox,.lp-textarea,.lp-select{border:1px solid var(--lp-border);background:var(--lp-bg);
              color:var(--lp-fg);border-radius:3px;padding:2px 6px;font:inherit;}
            .lp-textarea{font-family:Consolas,monospace;font-size:12px;vertical-align:top;}
            .lp-range{border:none;background:transparent;}
            .lp-dead{opacity:.55;pointer-events:none;}
            .lp-chart svg{display:block;max-width:100%;height:auto;}
            </style></head><body><div class="linqcode-results">
            """);

        if (chunks.Count == 0)
        {
            // 首次运行编译/启动宿主期间先给一句"正在运行"，避免面板看起来毫无反应。
            var placeholder = running ? "Results.Running" : "Results.Empty";
            builder.Append("<div class=\"lp-empty\">")
                .Append(WebUtility.HtmlEncode(LocalizationHub.Current?[placeholder] ?? string.Empty))
                .Append("</div>");
        }

        chartStates.Clear();

        // 每个块套一层带序号的容器：「从编辑器滚动结果」按块号 scrollIntoView，
        // 不必再从 HTML 结构里猜「这个表格属于第几次输出」。
        for (var blockIndex = 0; blockIndex < chunks.Count; blockIndex++)
        {
            AppendChunkHtml(builder, chunks[blockIndex], blockIndex, chartStates, dark, nestingLevel, nestedHtml, initialStates);
        }

        builder.Append("</div>")
            .Append(ChartInteractionScript)
            .Append(ControlBridgeScript)
            .Append(ControlCommandScript.Helpers)            .Append("</body></html>");
        return builder.ToString();
    }

    /// <summary>
    /// 把一个结果块渲染成 HTML（含 <c>lp-block</c> 定位外壳）。
    /// </summary>
    /// <remarks>
    /// 整页重建与流式增量追加共用这一段：两条路径各写一遍，迟早出现「追加出来的块与重建出来的不一样」。
    /// <paramref name="chartStates"/> 只增不清：整页重建由调用方先清空，追加则接着已渲染的图表编号往后排。
    /// </remarks>
    internal static void AppendChunkHtml(
        StringBuilder builder,
        ResultChunk chunk,
        int blockIndex,
        IList<ChartViewState> chartStates,
        bool dark,
        int nestingLevel,
        IReadOnlyDictionary<ResultChunk, string>? nestedHtml,
        IReadOnlyList<ChartViewState>? initialStates = null)
    {
        var blockStart = builder.Length;
        switch (chunk.Kind)
        {
            case ResultPayloadKind.Html:
                // 信任边界：Html 块来自用户自己的查询（Dump().ToHtmlString() 等），与脚本同属完全信任。
                // 原样注入 + WebView 启用脚本 + 结果目录映射是有意设计，不是安全沙箱。
                // 外部来源或 AI 生成的 HTML 不得走这条路，必须先按不可信内容净化。
                builder.Append(
                    nestedHtml is not null && nestedHtml.TryGetValue(chunk, out var nested)
                        ? nested
                        : ResultNesting.Apply(chunk.Html, nestingLevel));
                break;
            case ResultPayloadKind.Text:
                builder.Append("<pre class=\"lp-console\">")
                    .Append(WebUtility.HtmlEncode(chunk.Text ?? string.Empty))
                    .Append("</pre>");
                break;
            case ResultPayloadKind.Grid when chunk.Grid is not null:
                AppendGridHtml(builder, chunk);
                break;
            case ResultPayloadKind.Chart when chunk.Chart is not null:
            {
                var chartIndex = chartStates.Count;
                var chartState = initialStates is not null && chartIndex < initialStates.Count
                    ? initialStates[chartIndex]
                    : ChartViewState.Default;
                chartStates.Add(chartState);
                AppendChartHtml(builder, chunk, chartIndex, chartState, dark);
                break;
            }
            case ResultPayloadKind.Error:
                builder.Append("<div class=\"lp-exception\"><div class=\"lp-ex-type\">")
                    .Append(WebUtility.HtmlEncode(chunk.Error?.ExceptionType ?? "Error"))
                    .Append("</div><div>")
                    .Append(WebUtility.HtmlEncode(chunk.Error?.Message ?? chunk.Text ?? string.Empty))
                    .Append("</div>");
                var reportId = chunk.Error?.ReportId;
                if (!string.IsNullOrEmpty(reportId))
                {
                    var localizer = LocalizationHub.Current;
                    var reportText = localizer?.Format("Results.ReportId", reportId)
                        ?? "Report ID: " + reportId;
                    builder.Append("<div class=\"lp-error-report\">")
                        .Append(WebUtility.HtmlEncode(reportText))
                        .Append("</div>");
                }

                if (!string.IsNullOrEmpty(chunk.Error?.Details))
                {
                    builder.Append("<pre>").Append(WebUtility.HtmlEncode(chunk.Error.Details)).Append("</pre>");
                }

                builder.Append("</div>");
                break;
            default:
                builder.Append("<pre class=\"lp-console\">")
                    .Append(WebUtility.HtmlEncode(chunk.Text ?? string.Empty))
                    .Append("</pre>");
                break;
        }

        // 块本身可能什么都没写（例如空的 Html 块），此时不必留一个空锚点。
        if (builder.Length > blockStart)
        {
            builder.Insert(blockStart, $"<div class=\"lp-block\" data-lp-index=\"{blockIndex}\">");
            builder.Append("</div>");
        }
    }
}
