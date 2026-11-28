using System.Text;

namespace LinqCode.Core.Help;

/// <summary>反馈报告里如实呈现的环境事实；由各前端在运行时收集。</summary>
public sealed record FeedbackFacts(
    string AppVersion,
    string Frontend,
    string OperatingSystem,
    string Runtime,
    string Language);

/// <summary>
/// 离线反馈报告的纯格式化逻辑（不读环境、不写盘、不联网），便于单元测试。
/// 字段名用固定英文，方便按行解析；用户描述原样放在正文开头。
/// </summary>
public static class FeedbackReport
{
    public static string Build(FeedbackFacts facts, string? description)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var builder = new StringBuilder();
        builder.AppendLine("LinqCode - feedback report");
        builder.AppendLine("===============================");
        builder.AppendLine();

        if (!string.IsNullOrWhiteSpace(description))
        {
            builder.AppendLine("User description:");
            builder.AppendLine(description.Trim());
            builder.AppendLine();
        }

        builder.AppendLine("Version  : " + facts.AppVersion);
        builder.AppendLine("Frontend : " + facts.Frontend);
        builder.AppendLine("OS       : " + facts.OperatingSystem);
        builder.AppendLine("Runtime  : " + facts.Runtime);
        builder.AppendLine("Language : " + facts.Language);
        return builder.ToString();
    }
}
