using LinqCode.Runtime.Help;

namespace LinqCode.Arc.Services.Help;

/// <summary>
/// Arc 端的反馈报告入口：界面工程不引用 LinqCode.Runtime（架构测试拦），
/// 由服务层转调内核的实现，保证与 WPF 走同一条脱敏管道。
/// </summary>
public static class ArcFeedback
{
    public static string BuildReport(string? description) =>
        FeedbackReportBuilder.Build(description, "Avalonia");
}
