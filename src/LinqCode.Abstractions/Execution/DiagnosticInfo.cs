namespace LinqCode.Abstractions.Execution;

public enum DiagnosticSeverity
{
    Hidden,
    Info,
    Warning,
    Error,
}

/// <summary>编辑器/UI 可消费的诊断。行列均为 1 起。</summary>
public sealed record DiagnosticInfo(
    string Id,
    DiagnosticSeverity Severity,
    string Message,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn,
    string? FilePath = null)
{
    public bool IsError => Severity == DiagnosticSeverity.Error;
}
