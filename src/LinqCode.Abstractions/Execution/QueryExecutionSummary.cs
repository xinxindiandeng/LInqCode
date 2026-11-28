using LinqCode.Abstractions.Errors;

namespace LinqCode.Abstractions.Execution;

public sealed record QueryExecutionSummary(
    QueryStatus Status,
    TimeSpan Elapsed,
    ErrorDescriptor? Error = null);
