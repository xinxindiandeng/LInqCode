using System.Data.Common;
using LinqCode.Abstractions.Modules;

namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>
/// 一条异常的处理结论。<see cref="SuppressedReason"/> 非空表示不进报告，
/// 但调用方仍然照常继续抛（是否吞掉由业务层决定）。
/// </summary>
public sealed record ErrorClassification(ErrorSource Source, string? SuppressedReason)
{
    public bool ShouldReport => SuppressedReason is null;
}

/// <summary>
/// 异常分类器：把「取消」「用户脚本错误」这类预期异常挡在崩溃报告之外，
/// 并在调用点没有显式指定来源时给出更准确的 <see cref="ErrorSource"/>。
/// 之前这件事靠每个调用点自己记得填 <c>IsExpected</c>，漏一个就变成崩溃报告。
/// </summary>
public static class ErrorClassifier
{
    /// <summary>用户主动取消。</summary>
    public const string Cancelled = "cancelled";

    /// <summary>调用点标记的预期错误。</summary>
    public const string Expected = "expected";

    /// <summary>用户脚本自身的问题（语法/头部解析）。</summary>
    public const string UserScript = "user-script";

    public static ErrorClassification Classify(Exception exception, ErrorContext context)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(context);

        if (exception is OperationCanceledException)
        {
            return Suppress(Cancelled);
        }

        if (context.IsExpected)
        {
            return Suppress(Expected);
        }

        if (IsUserScriptError(exception))
        {
            return Suppress(UserScript);
        }

        return new ErrorClassification(ResolveSource(exception, context), null);
    }

    /// <summary>只有调用点没指定来源（默认 Application）时才做推断，避免覆盖显式归类。</summary>
    private static ErrorSource ResolveSource(Exception exception, ErrorContext context)
    {
        if (context.Source != ErrorSource.Application)
        {
            return context.Source;
        }

        return exception switch
        {
            ModuleException => ErrorSource.Module,
            DbException => ErrorSource.Driver,
            _ => context.Source,
        };
    }

    private static bool IsUserScriptError(Exception exception) =>
        exception is Core.Queries.QueryParseException;

    private static ErrorClassification Suppress(string reason) =>
        new(ErrorSource.Application, reason);
}
