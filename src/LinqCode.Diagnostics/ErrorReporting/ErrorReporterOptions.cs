namespace LinqCode.Diagnostics.ErrorReporting;

public sealed class ErrorReporterOptions
{
    public TimeSpan DedupeWindow { get; init; } = TimeSpan.FromMinutes(1);

    public int MaxGroups { get; init; } = 500;

    public int RecentCapacity { get; init; } = 500;

    /// <summary>关闭时仍有 ReportId（用于兼容旧调用），但不写 Sink。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>单组件每分钟最多写出多少条新报告；0 表示不限流。</summary>
    public int RateLimitPerMinute { get; init; } = 30;

    /// <summary>单个插件每分钟配额，比组件更紧（插件失败会连累宿主）。</summary>
    public int PluginRateLimitPerMinute { get; init; } = 20;
}
