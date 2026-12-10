using System.Text.RegularExpressions;

namespace LinqCode.Cli.Output;

/// <summary>
/// 把错误文本里的本机绝对路径折叠成文件名，供 <c>-format=json</c> 的 stdout 使用。
/// </summary>
/// <remarks>
/// 【为什么只在这一条路上做】日志里保留完整路径是有用的（排查要能点到文件）；
/// 而 stdout 是给别人程序消费的，吐出一台机器上的 <c>G:\学习demo\…\Database.cs</c>
/// 既没意义，也泄露了目录结构与用户名。日志层已有 <c>Redactor</c> 负责密钥，
/// 这里补的是「路径」这一维度，不合并进 Redactor 以免日志跟着变糊。
/// </remarks>
internal static partial class PathScrubber
{
    /// <summary>折叠绝对路径；URL 与文件名不受影响。</summary>
    /// <param name="text">错误文本（消息或栈）。</param>
    public static string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = WindowsPath().Replace(text, match => Path.GetFileName(match.Value));
        result = UnixPath().Replace(result, match => Path.GetFileName(match.Value));
        return result;
    }

    /// <summary>盘符路径：<c>C:\a\b\file.cs</c>。冒号、右括号与引号视作路径结束。</summary>
    [GeneratedRegex(@"(?<![\w])[A-Za-z]:\\[^\s""'<>|:)\]]*[^\s""'<>|:)\]\\.]", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPath();

    /// <summary>Unix 绝对路径：<c>/home/me/proj/file.cs</c>。前面的 <c>:</c> 排除 URL。</summary>
    [GeneratedRegex(@"(?<![\w:/])/(?:[^/\s""'<>|:)\]]+/)+[^/\s""'<>|:)\]]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnixPath();
}
