using Lp.Abstractions.Execution;

namespace Lp.Protocol.Messages;

public sealed record HelloRequest(
    int ProtocolVersion,
    string HostVersion,
    IReadOnlyList<string> Capabilities);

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
    int MaxChunks = 100_000);

public sealed record ExecuteQueryResponse(
    bool Success,
    QueryStatus Status,
    long ElapsedMs,
    ErrorPayload? Error);

public sealed record CancelQueryRequest(string QueryId);

public sealed record PingResponse(long ProcessId, DateTimeOffset UtcNow);
