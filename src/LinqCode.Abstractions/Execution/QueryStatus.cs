namespace LinqCode.Abstractions.Execution;

public enum QueryStatus
{
    Starting,
    Running,
    Completed,
    Cancelled,
    Failed,
}

public sealed record QueryStatusInfo(
    string QueryId,
    QueryStatus Status,
    string? Message,
    long ElapsedMs);
