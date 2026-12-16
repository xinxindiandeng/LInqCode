using System.Globalization;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

/// <summary>查询内的输出汇聚点：Dump 与控制台都写入同一条有序流。</summary>
public sealed partial class ResultsWriter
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
        Dispatcher = new Controls.ScriptDispatcher(queryId, WriteException);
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

    /// <summary>
    /// 本查询的结果区事件调度器：控件渲染时登记到这里，交互事件也从这里回到脚本。
    /// </summary>
    /// <remarks>
    /// 挂在 writer 上而不是另起一个 <c>AsyncLocal</c>：两者生命周期完全一致
    /// （一个查询一个 writer），分开维护只会多一个「忘了同步」的机会。
    /// </remarks>
    public Controls.ScriptDispatcher Dispatcher { get; }

    public FormatOptions FormatOptions { get; }

    public BuildOptions Limits { get; }

    /// <param name="toGrid">单次输出是否强制按数据网格渲染；<c>null</c> 表示跟随全局开关。</param>
    /// <param name="sourceLine">调用方在脚本里的行号（<c>[CallerLineNumber]</c>）；「从编辑器滚动结果」用它定位。</param>
    /// <param name="slot">可变槽位：同一槽位只保留最后一块（<c>DumpContainer</c> 用）；null 为普通追加。</param>
    public void WriteObject(object? value, string? title = null, int? maxDepth = null, bool? toGrid = null, int? sourceLine = null, string? slot = null)
    {
        if (value is null)
        {
            WriteScalar("null", title, sourceLine, slot);
            return;
        }

        // 行列数据源直接铺成数据网格：DataTable 的普通反射图会把 Columns→DataType→Assembly
        // →DefinedTypes 整个掀开（两行数据实测能产出几 MB），DataReader 更是只剩游标内部状态。
        if (TryWriteTable(value, title, sourceLine, slot))
        {
            return;
        }

        var limits = maxDepth is { } depth
            ? Limits with { MaxDepth = Math.Max(depth, 0) }
            : Limits;
        var node = _builder.Build(value, limits);
        // 显式参数优先于菜单开关：脚本里写 Dump(toGrid: true) 就该出网格，不受当前勾选状态影响。
        var grid = toGrid ?? ResultDisplayOptions.ToGrid;
        var options = FormatOptions.ToGrid == grid ? FormatOptions : FormatOptions with { ToGrid = grid };
        var html = _html.Format(node, options);
        if (!string.IsNullOrEmpty(title))
        {
            html = "<div class=\"lp-title\">" + System.Net.WebUtility.HtmlEncode(title) + "</div>" + html;
        }

        // 图形界面不需要纯文本时跳过第二遍格式化（大对象的文本展开与 HTML 同量级）。
        var text = options.EmitPlainText ? _text.Format(node, options) : null;
        // 结构化消费方（CLI 的 JSON）解析不了 HTML 横表：同一块内容再给一份网格载荷。
        var payload = options.EmitGridPayload ? BuildGrid(node, options) : null;
        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            payload is null ? ResultPayloadKind.Html : ResultPayloadKind.Grid,
            title,
            text,
            html,
            null,
            DateTimeOffset.Now,
            payload,
            SourceLine: sourceLine,
            Slot: slot));
    }

    public void WriteText(string text, string? title = null, int? sourceLine = null, string? slot = null)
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
            DateTimeOffset.Now,
            SourceLine: sourceLine,
            Slot: slot));
    }

    /// <summary>
    /// 原样输出一段 HTML（参考实现的 <c>Util.RawHtml</c>）。
    /// </summary>
    /// <remarks>
    /// 与 Dump 产物的区别只在「谁负责转义」：这里信任调用方给的标记。
    /// 与结果区渲染 HTML 块同一套信任边界 —— 脚本作者与查询代码同权限，不是外部内容。
    /// </remarks>
    /// <param name="plainText">
    /// 同一内容的纯文本形态；<c>null</c> 表示按 <see cref="FormatOptions.EmitPlainText"/> 现场转换。
    /// </param>
    public void WriteHtml(string html, string? title = null, int? sourceLine = null, string? slot = null, string? plainText = null)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return;
        }

        // 文本形态不是「只有 GUI 才用得到」的附加物：终端（lprun 的 text 模式）、剪贴板兜底、
        // WebView 崩溃后的降级面板都靠它。缺了这一份，那些地方只能把原始标记直接打出来。
        var text = plainText ?? (FormatOptions.EmitPlainText ? LinqCode.Core.Text.HtmlToText.Convert(html) : null);
        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            ResultPayloadKind.Html,
            title,
            text,
            html,
            null,
            DateTimeOffset.Now,
            SourceLine: sourceLine,
            Slot: slot));
    }

    /// <summary>
    /// 输出一张图表。数据已经规范化（空系列、NaN、无穷大都在 <see cref="ChartSpec.Normalize"/> 里处理），
    /// 这里只负责编号与投递，不再碰绘图相关的东西。
    /// </summary>
    public void WriteChart(ChartSpec? spec, string? title = null)
    {
        var normalized = ChartSpec.Normalize(spec) with { Title = title ?? spec?.Title };
        Emit(new ResultChunk(
            QueryId,
            Interlocked.Increment(ref _sequence),
            ResultPayloadKind.Chart,
            string.IsNullOrWhiteSpace(normalized.Title) ? null : normalized.Title,
            null,
            null,
            null,
            DateTimeOffset.Now,
            Chart: normalized));
    }

    /// <summary>把查询期间真正执行的 SQL 文本送到结果页签的 SQL 面板。</summary>
    public void WriteSql(string sql)    {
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

    private void WriteScalar(string text, string? title, int? sourceLine, string? slot) =>
        WriteText(text, title, sourceLine, slot);

    /// <summary>控件事件处理器抛出的异常：显示成普通错误块，会话继续。</summary>
    /// <remarks>
    /// 复用 <c>Error.QueryFailed</c> 这个资源键而不是新造一个：
    /// 缺资源的键在界面上会显示成空白，而「处理器崩了」恰恰是最需要看清原因的时刻。
    /// </remarks>
    private void WriteException(Exception exception)
    {
        WriteError(new ErrorPayload(
            "HOST.CONTROL_HANDLER_FAILED",
            "Error.QueryFailed",
            "控件事件处理器抛出异常：" + exception.Message,
            exception.ToString(),
            exception.GetType().FullName));
    }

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
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"[输出过多，仅保留前 {FormatOptions.MaxChunks} 条]"),
                null,
                null,
                DateTimeOffset.Now));
        }
    }
}
