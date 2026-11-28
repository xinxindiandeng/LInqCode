namespace LinqCode.Abstractions.Execution;

public sealed record CompileResult(
    bool IsSuccess,
    CompiledQuery? Query,
    IReadOnlyList<DiagnosticInfo> Diagnostics,
    IReadOnlyList<string> MissingReferences,
    TimeSpan Elapsed,
    bool FromCache)
{
    public bool HasErrors => Diagnostics.Any(d => d.IsError);
}
