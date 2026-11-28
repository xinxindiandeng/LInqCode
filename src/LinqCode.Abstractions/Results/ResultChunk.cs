using LinqCode.Abstractions.Execution;
using LinqCode.Core.Charts;

namespace LinqCode.Abstractions.Results;

public enum ResultPayloadKind
{
    Text,
    Html,
    Error,
    Image,
    Grid,
    Sql,

    /// <summary>图表：数据在 <see cref="ResultChunk.Chart"/>，怎么画由前端决定。</summary>
    Chart,
}

/// <summary>可序列化的表格载荷。单元格已格式化为 invariant 字符串，跨进程无需 UI/DataTable 类型。</summary>
public sealed record GridPayload(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string?>> Rows,
    int? TotalRows);

/// <summary>结果块。带序号，Console 与 Dump 的顺序由此保证。</summary>
/// <remarks>
/// <see cref="Chart"/> 直接复用内核的 <see cref="ChartSpec"/> 而不是另立一套可序列化载荷：
/// 图形描述本来就是纯数据（字符串 + double），跨进程走 JSON 没有障碍，
/// 多一层映射只会多一个「两边字段对不齐」的地方。
/// </remarks>
/// <param name="SourceLine">
/// 产出这一块的脚本行号（1 起，来自 <c>[CallerLineNumber]</c>）；未知为 <c>null</c>。
/// 「从编辑器滚动结果」靠它把光标行映射到结果块，没有它只能退化成滚到末尾。
/// </param>
public sealed record ResultChunk(
    string QueryId,
    long Sequence,
    ResultPayloadKind Kind,
    string? Title,
    string? Text,
    string? Html,
    ErrorPayload? Error,
    DateTimeOffset Timestamp,
    GridPayload? Grid = null,
    ChartSpec? Chart = null,
    int? SourceLine = null);
