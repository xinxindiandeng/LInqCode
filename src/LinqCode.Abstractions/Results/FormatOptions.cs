using LinqCode.Core.Results;

namespace LinqCode.Abstractions.Results;

public sealed record FormatOptions
{
    public bool Inline { get; init; }

    public bool IsDarkTheme { get; init; }

    /// <summary>把单个对象渲染成一行横表（数据网格）；由「视图 → 结果转数据网格」开关决定。</summary>
    public bool ToGrid { get; init; }

    public int MaxDepth { get; init; } = 20;

    public int MaxElements { get; init; } = 1000;

    /// <summary>单个字符串值最多保留的字符数；防止一段超大文本同时拖垮 IPC 与 WebView。</summary>
    public int MaxStringLength { get; init; } = 1_000_000;

    /// <summary>单次 SQL 结果集最多物化的行数；超出部分不跨进程传输。</summary>
    public int MaxRows { get; init; } = 10000;

    /// <summary>单次查询最多产生的输出块数；超出后只发一条截断提示。</summary>
    public int MaxChunks { get; init; } = 100_000;

    /// <summary>
    /// 是否为对象 Dump 额外生成一份纯文本（<see cref="ResultChunk.Text"/>）。
    /// </summary>
    /// <remarks>
    /// 图形界面只按 HTML 渲染，纯文本只有剪贴板/WebView 降级才用得到；关掉可省掉
    /// 每个 Dump 的第二遍格式化，并把跨进程载荷减半。CLI 与调试输出仍然需要，默认开启。
    /// </remarks>
    public bool EmitPlainText { get; init; } = true;

    /// <summary>
    /// 是否为 SQL 结果集额外生成一份 HTML 表格（<see cref="ResultChunk.Html"/>）。
    /// </summary>
    /// <remarks>
    /// 图形界面的 Grid 块直接用 <see cref="ResultChunk.Grid"/> 渲染，HTML 只有 CLI 的
    /// <c>--html</c> 导出才消费；关掉可省掉每个结果集一遍全表编码。CLI 默认开启。
    /// </remarks>
    public bool EmitGridHtml { get; init; } = true;

    /// <summary>
    /// 横表（<c>Dump(toGrid: true)</c> 或顶层匿名对象）是否为对象额外生成一份结构化网格载荷
    /// （<see cref="ResultChunk.Grid"/>，块类型随之变成 <see cref="ResultPayloadKind.Grid"/>）。
    /// </summary>
    /// <remarks>
    /// 图形界面从 HTML 横表里还原表格，不需要这份副本，默认关闭；CLI 的 <c>-format=json</c>
    /// 是纯数据消费方，拿不到 HTML 里的单元格，只有这份载荷能给它列与行。
    /// </remarks>
    public bool EmitGridPayload { get; init; }

    public static FormatOptions Default { get; } = new();
}

public interface IResultsFormatter
{
    string Format(ObjectNode node, FormatOptions options);
}
