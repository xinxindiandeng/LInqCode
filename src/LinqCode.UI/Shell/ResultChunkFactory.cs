using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

/// <summary>结果块构造与编译诊断写入，运行、调试两条路径共用。</summary>
internal static class ResultChunkFactory
{
    /// <summary>已登记到规范 §7.3 的错误码：Code 进日志，MessageKey 进本地化文案。</summary>
    internal readonly record struct UiError(string Code, string MessageKey)
    {
        public static readonly UiError Unexpected = new("UI.UNEXPECTED", "Error.Unexpected");
        public static readonly UiError NuGetFailed = new("UI.NUGET_FAILED", "Error.NuGetFailed");
        public static readonly UiError ConnectionResolveFailed =
            new("UI.CONNECTION_RESOLVE_FAILED", "Error.ConnectionResolveFailed");
        public static readonly UiError ConnectionRequired =
            new("UI.CONNECTION_REQUIRED", "Error.SqlNeedsConnection");
        public static readonly UiError DebugStartFailed = new("UI.DEBUG_START_FAILED", "Error.DebugFailed");
        public static readonly UiError DebugUnsupported = new("UI.DEBUG_UNSUPPORTED", "Error.DebugUnsupported");
        public static readonly UiError CompileFailed = new("RT.COMPILE_FAILED", "Error.CompileFailed");
    }

    public static ResultChunk Text(QueryTabViewModel tab, string text) =>
        new(tab.QueryId, 0, ResultPayloadKind.Text, null, text, null, null, DateTimeOffset.Now);

    public static ResultChunk Error(
        QueryTabViewModel tab,
        string message,
        string details,
        string? stackTrace,
        UiError? error = null)
    {
        var kind = error ?? UiError.Unexpected;
        return new(
            tab.QueryId,
            0,
            ResultPayloadKind.Error,
            null,
            message,
            null,
            new ErrorPayload(kind.Code, kind.MessageKey, message, details, null, stackTrace),
            DateTimeOffset.Now);
    }

    public static void AddDiagnostics(QueryTabViewModel tab, CompileResult result, ILocalizer localizer)
    {
        var errors = result.Diagnostics.Where(d => d.IsError).Take(50).ToArray();
        if (errors.Length == 0)
        {
            tab.AddChunk(Error(
                tab,
                localizer["Error.CompileFailed"],
                result.MissingReferences.Count > 0
                    ? localizer.Format("Error.MissingReferences", string.Join(", ", result.MissingReferences))
                    : localizer["Error.CompileFailed"],
                null,
                UiError.CompileFailed));
            return;
        }

        foreach (var diagnostic in errors)
        {
            tab.AddChunk(Error(
                tab,
                localizer["Error.CompileFailed"],
                $"{diagnostic.Id} ({diagnostic.StartLine},{diagnostic.StartColumn}): {diagnostic.Message}",
                null,
                UiError.CompileFailed));
        }
    }
}
