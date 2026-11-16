using Lp.Abstractions.Errors;

namespace Lp.Abstractions.Execution;

public sealed record QueryExecutionSummary(
    QueryStatus Status,
    TimeSpan Elapsed,
    ErrorDescriptor? Error = null);
