namespace LinqCode.Abstractions.Execution;

/// <summary>跨进程错误。只传结构化摘要，不传原始异常对象。</summary>
public sealed record ErrorPayload(
    string Code,
    string MessageKey,
    string Message,
    string? Details = null,
    string? ExceptionType = null,
    string? StackTrace = null,
    string? ReportId = null);
