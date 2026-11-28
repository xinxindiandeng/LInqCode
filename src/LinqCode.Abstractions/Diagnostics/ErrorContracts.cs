namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>错误来源；用于分流内核、模块、驱动、应用、插件与 AI 缺陷。</summary>
public enum ErrorSource
{
    Kernel,
    Driver,
    Application,
    Plugin,
    Host,
    Cli,
    Process,

    /// <summary>内置模块自身失败（激活/关闭）；内核自身失败仍用 <see cref="Kernel"/>。</summary>
    Module = 7,

    /// <summary>AI 子系统失败；原来是混在 <see cref="Application"/> 里靠 ComponentId 区分。</summary>
    Ai = 8,
}

public enum ErrorSeverity
{
    Information,
    Warning,
    Error,
    Fatal,
}

/// <summary>上报上下文。异常对象在此边界立即转成结构化报告，不跨 ALC 保留。</summary>
public sealed record ErrorContext
{
    public static ErrorContext Empty { get; } = new();

    public ErrorSource Source { get; init; } = ErrorSource.Application;

    public ErrorSeverity Severity { get; init; } = ErrorSeverity.Error;

    public string? ComponentId { get; init; }

    public string? ModuleId { get; init; }

    public string? PluginId { get; init; }

    public string? DriverId { get; init; }

    public string? CorrelationId { get; init; }

    public string? Operation { get; init; }

    /// <summary>业务预期错误（取消、用户输入错误等）不进入崩溃报告。</summary>
    public bool IsExpected { get; init; }

    public IReadOnlyDictionary<string, string>? Attributes { get; init; }
}

/// <summary>归一化后的错误报告；不持有 Exception、TargetSite 或插件对象。</summary>
public sealed record ErrorReport(
    string ReportId,
    string Fingerprint,
    ErrorSource Source,
    ErrorSeverity Severity,
    string ExceptionType,
    string Message,
    string? StackTrace,
    string? ComponentId,
    string? ModuleId,
    string? PluginId,
    string? DriverId,
    string? Operation,
    string? CorrelationId,
    DateTimeOffset Timestamp,
    int SuppressedCount,
    IReadOnlyDictionary<string, string>? Attributes);

public sealed record ErrorGroup(
    string Fingerprint,
    ErrorSource Source,
    string? ComponentId,
    string? PluginId,
    string ExceptionType,
    string Message,
    string LastReportId,
    int Count,
    int SuppressedCount,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen);

/// <summary>错误 Sink。实现不得抛出；失败由 reporter 记 fallback 日志。</summary>
public interface IErrorSink
{
    void Write(ErrorReport report);

    void Flush();
}

/// <summary>内存诊断查询；由 reporter 直接实现，模块/面板只依赖此契约。</summary>
public interface IDiagnosticsQuery
{
    IReadOnlyList<ErrorReport> Recent(int limit = 100);

    ErrorReport? Find(string reportId);

    IReadOnlyList<ErrorGroup> Groups(int limit = 100);
}

/// <summary>诊断模块的稳定标识；UI 只引用该契约，不依赖具体模块实现。</summary>
public static class DiagnosticsContract
{
    public const string ModuleId = "lp.diagnostics";

    public const string OpenCommand = "diagnostics.open";

    public const string PanelTarget = "diagnostics.panel";
}

/// <summary>把近期错误与宿主日志打包成可上报的 zip；实现必须自行脱敏，不包含脚本正文与连接字符串。</summary>
public interface IDiagnosticsExporter
{
    Task<string> ExportAsync(string zipPath, CancellationToken cancellationToken = default);
}

/// <summary>异常上报入口。所有层共用同一 ReportId / CorrelationId 规则。</summary>
public interface IErrorReporter
{
    string? LastReportId { get; }

    string Report(Exception exception, string source);

    void Flush();

    string? CurrentCorrelationId => null;

    IDisposable BeginCorrelation(string correlationId) => NullCorrelationScope.Instance;

    string Report(Exception exception, ErrorContext context)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(context);
        return Report(exception, context.ComponentId ?? context.Source.ToString());
    }
}

/// <summary>不启用关联 ID 的实现共用的空作用域。</summary>
public sealed class NullCorrelationScope : IDisposable
{
    public static NullCorrelationScope Instance { get; } = new();

    private NullCorrelationScope()
    {
    }

    public void Dispose()
    {
    }
}
