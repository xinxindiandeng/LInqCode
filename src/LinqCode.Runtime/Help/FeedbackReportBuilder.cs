using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using LinqCode.Core.Help;
using LinqCode.Diagnostics.Redaction;

namespace LinqCode.Runtime.Help;

/// <summary>
/// 收集本机事实并生成反馈报告文本。写盘前统一走 <see cref="Redactor"/>，
/// 与日志、转储共用同一条脱敏管道（项目硬约束）。
/// </summary>
/// <remarks>
/// 只读版本、系统、运行时与界面语言，不碰脚本内容、连接串与凭据；
/// <paramref name="description"/> 是用户自己填写的描述，同样先脱敏再落盘。
/// </remarks>
public static class FeedbackReportBuilder
{
    public static string Build(string? description, string frontend)
    {
        var version = Assembly.GetEntryAssembly()?.GetName().Version
            ?? typeof(FeedbackReportBuilder).Assembly.GetName().Version;
        var facts = new FeedbackFacts(
            version is null ? "unknown" : version.ToString(3),
            frontend,
            RuntimeInformation.OSDescription,
            RuntimeInformation.FrameworkDescription,
            CultureInfo.CurrentUICulture.Name);
        return Redactor.Redact(FeedbackReport.Build(facts, description));
    }
}
