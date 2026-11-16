using Lp.Abstractions.Execution;

namespace Lp.Abstractions.Results;

public enum ResultPayloadKind
{
    Text,
    Html,
    Error,
    Image,
    Grid,
    Sql,
}

/// <summary>可序列化的表格载荷。单元格已格式化为 invariant 字符串，跨进程无需 UI/DataTable 类型。</summary>
public sealed record GridPayload(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string?>> Rows,
    int? TotalRows);

/// <summary>结果块。带序号，Console 与 Dump 的顺序由此保证。</summary>
public sealed record ResultChunk(
    string QueryId,
    long Sequence,
    ResultPayloadKind Kind,
    string? Title,
    string? Text,
    string? Html,
    ErrorPayload? Error,
    DateTimeOffset Timestamp,
    GridPayload? Grid = null);
