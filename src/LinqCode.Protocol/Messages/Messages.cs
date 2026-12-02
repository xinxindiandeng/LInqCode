using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;

namespace LinqCode.Protocol.Messages;

public sealed record HelloRequest(
    int ProtocolVersion,
    string HostVersion,
    IReadOnlyList<string> Capabilities,
    string? Token = null);

public sealed record HelloResponse(
    int ProtocolVersion,
    bool Accepted,
    string? Reason,
    string HostVersion);

public sealed record ExecuteQueryRequest(
    string QueryId,
    string AssemblyPath,
    string? PdbPath,
    string? EntryTypeName,
    string? EntryMethodName,
    bool IsProgram,
    bool AutoDumpResult,
    string? ConnectionName,
    IReadOnlyList<string> Args,
    string? DriverId = null,
    string? ConnectionString = null,
    string? AttachFile = null,
    bool IsDarkTheme = false,
    IReadOnlyList<string>? ReferencePaths = null,
    int MaxDepth = 20,
    int MaxElements = 1000,
    int MaxStringLength = 1_000_000,
    int MaxRows = 10000,
    int MaxChunks = 100_000,
    bool ToGrid = false,
    bool GenerateHeadings = false,
    // 默认 true：缺字段的旧客户端仍拿到纯文本（协议向前兼容）。
    // 图形界面只渲染 HTML，显式传 false 可省掉每个 Dump 的第二遍纯文本格式化与约一倍载荷。
    bool NeedsPlainText = true);

public sealed record ExecuteQueryResponse(
    bool Success,
    QueryStatus Status,
    long ElapsedMs,
    ErrorPayload? Error);

public sealed record CancelQueryRequest(string QueryId);

public sealed record PingResponse(long ProcessId, DateTimeOffset UtcNow);

/// <summary>
/// 结果区里发生的一次控件交互（客户端 → 宿主）。
/// </summary>
/// <remarks>
/// 【为什么载荷里带 <c>QueryId</c>】宿主进程可能刚跑完上一个查询、下一个已经起来；
/// 只靠「当前在跑的那个」会把事件投给错的脚本 —— 表现为「点了一下，另一个查询的结果变了」。
/// </remarks>
/// <param name="QueryId">事件属于哪个查询。</param>
/// <param name="Event">控件标识与当前值。</param>
public sealed record SendInputRequest(string QueryId, ControlEvent Event);

/// <summary>宿主是否认领了这条事件（控件没登记过时为 <see langword="false"/>）。</summary>
/// <param name="Handled">有没有找到对应的控件。</param>
public sealed record SendInputResponse(bool Handled);
