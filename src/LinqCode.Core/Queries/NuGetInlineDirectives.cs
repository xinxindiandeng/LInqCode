using System.Text;

namespace LinqCode.Core.Queries;

/// <summary>脚本正文里的内联 <c>#r "nuget:…"</c>：解析成包引用，并在编译前把指令行剥掉。</summary>
/// <remarks>
/// 【为什么需要】Roslyn 只在脚本模式下认 <c>#r</c>，而本主机的语句/表达式脚本大量走普通包装器（类模式）：
/// 指令要么被当成 trivia 静默丢弃，要么报 CS7011「仅脚本中允许使用 #r」——两种都会把
/// 「没实现」伪装成「写错了」。所以在文档加载时把 nuget 形式转成头部的 NuGet 引用，
/// 编译前再按等长空格覆盖指令行。
/// <para>
/// 【代价】行级扫描不区分字符串与注释：一行写在逐字字符串里、又恰好以 <c>#r "nuget:</c> 开头的内容会被误剥。
/// 这种写法在查询脚本里几乎不存在；真出现时再换成 Roslyn 指令解析。
/// </para>
/// </remarks>
public static class NuGetInlineDirectives
{
    private const string Keyword = "#r";
    private const string NuGetScheme = "nuget:";

    /// <summary>取出正文里声明的全部包引用，按出现顺序；重复的包交给调用方去重。</summary>
    public static IReadOnlyList<NuGetReference> Parse(string code)
    {
        var packages = new List<NuGetReference>();
        Rewrite(code, packages);
        return packages;
    }

    /// <summary>把 nuget 形式的指令行覆盖成等长空格：行号、字符偏移与断点位置都不变。</summary>
    public static string Strip(string code) => Rewrite(code, null);

    /// <summary>找第一条「是 <c>#r</c> 但不是合法 nuget 形式」的指令行号（1 基），供友好诊断用。</summary>
    public static bool TryFindUnsupported(string code, out int line)
    {
        ArgumentNullException.ThrowIfNull(code);
        var lines = code.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (TryRead(lines[index], out var reference) && reference is null)
            {
                line = index + 1;
                return true;
            }
        }

        line = 0;
        return false;
    }

    private static string Rewrite(string code, List<NuGetReference>? packages)
    {
        ArgumentNullException.ThrowIfNull(code);
        var builder = new StringBuilder(code.Length);
        var index = 0;
        while (index < code.Length)
        {
            var lineEnd = code.IndexOfAny(['\r', '\n'], index);
            var next = lineEnd < 0 ? code.Length : lineEnd;
            var line = code[index..next];
            if (TryRead(line, out var reference) && reference is not null)
            {
                packages?.Add(reference);
                builder.Append(' ', line.Length);
            }
            else
            {
                // 非 nuget 的 #r 原样保留：语言服务仍会报 CS7011，用户看得见；
                // 编译入口另外给一条「请用 <Reference>」的友好诊断。
                builder.Append(line);
            }

            if (lineEnd < 0)
            {
                break;
            }

            if (code[lineEnd] == '\r' && lineEnd + 1 < code.Length && code[lineEnd + 1] == '\n')
            {
                builder.Append("\r\n");
                index = lineEnd + 2;
            }
            else
            {
                builder.Append(code[lineEnd]);
                index = lineEnd + 1;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// 识别一行 <c>#r</c> 指令：返回 false 表示这一行根本不是指令；
    /// 返回 true 但 <paramref name="reference"/> 为 null 表示是 #r 但不是可用的 nuget 形式。
    /// </summary>
    private static bool TryRead(string line, out NuGetReference? reference)
    {
        reference = null;
        var trimmed = line.TrimStart();
        // #r 后面必须跟空白（#region 之类不是引用指令）。
        if (!trimmed.StartsWith(Keyword, StringComparison.Ordinal)
            || (trimmed.Length > Keyword.Length && !char.IsWhiteSpace(trimmed[Keyword.Length])))
        {
            return false;
        }

        var rest = trimmed[Keyword.Length..].TrimStart();
        // 没有引号的写法不是 Roslyn 的 #r 语法，交给编译器自己报。
        if (rest.Length == 0 || rest[0] != '"')
        {
            return false;
        }

        var close = rest.IndexOf('"', 1);
        if (close < 0)
        {
            return false;
        }

        var argument = rest[1..close].Trim();
        if (!argument.StartsWith(NuGetScheme, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var package = NuGetReference.Parse(argument[NuGetScheme.Length..]);
        if (package.Id.Length == 0)
        {
            return true;
        }

        reference = package;
        return true;
    }
}
