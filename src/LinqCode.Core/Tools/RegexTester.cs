using System.Text.RegularExpressions;

namespace LinqCode.Core.Tools;

/// <summary>捕获组的一次命中结果（第 0 组是整段匹配）。</summary>
public sealed record RegexGroupInfo(string Name, int Index, int Length, string Value);

/// <summary>一次正则匹配：位置、长度、文本与全部捕获组。</summary>
public sealed record RegexMatchInfo(int Index, int Length, string Value, IReadOnlyList<RegexGroupInfo> Groups);

/// <summary>
/// 正则求值结果。<see cref="IsValid"/> 为 false 时 <see cref="Error"/> 是可直接展示的原因，
/// 其余字段为空——界面据此只显示错误行。
/// </summary>
public sealed record RegexEvaluation(
    bool IsValid,
    string? Error,
    string? Replacement,
    IReadOnlyList<RegexMatchInfo> Matches)
{
    /// <summary>命中条数。</summary>
    public int Count => Matches.Count;
}

/// <summary>
/// 交互式正则求值器（工具菜单）的纯逻辑：匹配、捕获组与替换预览。
/// </summary>
/// <remarks>
/// 用户输入的正则不可信：灾难性回溯会让界面卡死，所以每次求值都带超时；
/// 超时与语法错误都收敛成 <see cref="RegexEvaluation.IsValid"/>，不抛给界面。
/// </remarks>
public static class RegexTester
{
    /// <summary>默认匹配超时（毫秒）。</summary>
    public const int DefaultTimeoutMs = 1000;

    private const int MinTimeoutMs = 50;

    private const int MaxTimeoutMs = 10_000;

    /// <summary>求值；<paramref name="replacement"/> 为 null 时不做替换预览。</summary>
    public static RegexEvaluation Evaluate(
        string? pattern,
        string? input,
        string? replacement = null,
        RegexOptions options = RegexOptions.None,
        int timeoutMs = DefaultTimeoutMs)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return new RegexEvaluation(false, "正则表达式不能为空。", null, []);
        }

        Regex regex;
        try
        {
            regex = new Regex(
                pattern,
                options | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, MinTimeoutMs, MaxTimeoutMs)));
        }
        catch (ArgumentException ex)
        {
            return new RegexEvaluation(false, $"正则语法错误：{ex.Message}", null, []);
        }

        var text = input ?? string.Empty;
        var matches = new List<RegexMatchInfo>();
        var replaced = replacement is null ? null : new List<string>();
        try
        {
            foreach (Match match in regex.Matches(text))
            {
                if (!match.Success)
                {
                    continue;
                }

                var groups = new List<RegexGroupInfo>(match.Groups.Count);
                foreach (Group group in match.Groups)
                {
                    if (group.Success)
                    {
                        groups.Add(new RegexGroupInfo(group.Name, group.Index, group.Length, group.Value));
                    }
                }

                matches.Add(new RegexMatchInfo(match.Index, match.Length, match.Value, groups));
                replaced?.Add(match.Result(replacement!));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return new RegexEvaluation(false, "匹配超时，请简化正则表达式。", null, []);
        }

        return new RegexEvaluation(
            true,
            null,
            replaced is null ? null : string.Join(Environment.NewLine, replaced),
            matches);
    }
}
