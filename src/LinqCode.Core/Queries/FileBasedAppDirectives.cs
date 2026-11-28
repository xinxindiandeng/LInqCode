using System.Text;

namespace LinqCode.Core.Queries;

/// <summary>
/// 解析 .NET 10 File-Based App（单文件 C# 应用）文件顶部的 <c>#:</c> 指令。
/// </summary>
/// <remarks>
/// 【是什么】.NET 10 SDK 允许用单个 .cs 文件代替 .csproj：文件顶部的
/// <c>#:package</c> / <c>#:sdk</c> / <c>#:property</c> / <c>#:project</c> 就是项目配置，
/// 外加 Unix 下直接执行时使用的 shebang。
/// <para>
/// 【为什么在这里解析】本宿主没有 MSBuild，指令只能翻译到已有的查询头部：
/// <c>#:package</c> → <c>&lt;NuGetReference&gt;</c>，其余指令当前没有等价物，只能给出警告。
/// 这样打开或运行一个 .cs 文件就能复用既有的 NuGet 还原与编译管线，而不是再建一套项目系统。
/// </para>
/// <para>
/// 【怎么剥离】编译器和语言服务都不认识 <c>#:</c>（会被当成非法预处理指令），
/// 所以把指令行整行替换成等长空格：行号、字符偏移、断点位置全部保持不变，
/// 诊断映射和格式化都不会因为少了几行而错位。
/// </para>
/// </remarks>
public static class FileBasedAppDirectives
{
    private const string Package = "#:package";
    private const string Sdk = "#:sdk";
    private const string Property = "#:property";
    private const string Project = "#:project";
    private const string Shebang = "#!";

    /// <summary>解析结果：可直接映射到查询头部的包引用，以及无法映射时的警告。</summary>
    public sealed record DirectiveSet(
        IReadOnlyList<NuGetReference> Packages,
        IReadOnlyList<string> Warnings);

    /// <summary>
    /// 只识别文件头部的指令：遇到第一条真正的代码后即停止。
    /// </summary>
    /// <remarks>
    /// 允许头部区域混有空白、注释和 using 指令——File-Based App 的指令通常就写在
    /// <c>#!/usr/bin/env dotnet</c> 与 using 之间；写在代码之后的 <c>#:</c> 不再生效，
    /// 与官方 SDK 的"指令必须在代码之前"一致。
    /// </remarks>
    public static DirectiveSet Parse(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var packages = new List<NuGetReference>();
        var warnings = new List<string>();
        Scan(code, line => Handle(line, packages, warnings));
        return new DirectiveSet(packages, warnings);
    }

    /// <summary>把头部指令行替换成等长空格，返回可交给编译器/语言服务的代码。</summary>
    public static string StripDirectives(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return Scan(code, onDirective: null);
    }

    /// <summary>
    /// 把 <c>#:</c> 指令写入查询头部；仅用于没有 XML 头部的 .cs 文件。
    /// </summary>
    /// <remarks>
    /// 每次调用都先清空再重建 NuGet 引用，保证"编辑指令后再运行"不会留下旧包；
    /// 警告按文本去重，重复解析不会刷屏。
    /// </remarks>
    public static void Apply(QueryHeader header, string code)
    {
        ArgumentNullException.ThrowIfNull(header);
        var parsed = Parse(code);
        header.NuGetReferences.Clear();
        header.NuGetReferences.AddRange(parsed.Packages);
        foreach (var warning in parsed.Warnings)
        {
            header.AddWarning(warning);
        }
    }

    /// <summary>
    /// 逐行扫描头部，按需回调指令并输出剥离后的文本。
    /// </summary>
    /// <remarks>
    /// 输出始终与输入等长（指令行用空格填充、换行符原样复制），
    /// 这是保证编辑器光标、断点、诊断行号不错位的前提。
    /// </remarks>
    private static string Scan(string code, Action<string>? onDirective)
    {
        var builder = new StringBuilder(code.Length);
        var index = 0;
        while (index < code.Length)
        {
            var lineEnd = code.IndexOfAny(['\r', '\n'], index);
            var next = lineEnd < 0 ? code.Length : lineEnd;
            var line = code[index..next];
            var trimmed = line.Trim();

            if (trimmed.StartsWith("#:", StringComparison.Ordinal)
                || trimmed.StartsWith(Shebang, StringComparison.Ordinal))
            {
                onDirective?.Invoke(trimmed);
                builder.Append(' ', line.Length);
            }
            else if (IsHeaderRegionLine(trimmed))
            {
                builder.Append(line);
            }
            else
            {
                // 第一条真正的代码：后面的内容原样保留，不再识别指令。
                builder.Append(code, index, code.Length - index);
                return builder.ToString();
            }

            if (lineEnd < 0)
            {
                return builder.ToString();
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

    /// <summary>头部区域内允许出现：空白、行注释、块注释、using 指令。</summary>
    private static bool IsHeaderRegionLine(string trimmed)
    {
        if (trimmed.Length == 0
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("/*", StringComparison.Ordinal))
        {
            return true;
        }

        if (!trimmed.StartsWith("using", StringComparison.Ordinal))
        {
            return false;
        }

        var rest = trimmed["using".Length..].TrimStart();
        // using var x = ...; 与 using (...) 是语句，不是 using 指令，出现即代表代码开始。
        return rest.Length > 0
            && !rest.StartsWith('(')
            && rest != "var"
            && !rest.StartsWith("var ", StringComparison.Ordinal);
    }

    private static void Handle(string line, List<NuGetReference> packages, List<string> warnings)
    {
        if (line.StartsWith(Shebang, StringComparison.Ordinal))
        {
            // shebang 只服务于 Unix 直接执行，宿主内没有语义，静默忽略。
            return;
        }

        if (TryArgument(line, Package, out var package))
        {
            if (package.Length == 0)
            {
                warnings.Add("#:package 缺少包名，已忽略。");
                return;
            }

            packages.Add(NuGetReference.Parse(package));
            return;
        }

        if (TryArgument(line, Sdk, out var sdk))
        {
            if (!string.Equals(sdk, "Microsoft.NET.Sdk", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"宿主只提供 Microsoft.NET.Sdk，已忽略 #:sdk {sdk}。");
            }

            return;
        }

        if (TryArgument(line, Property, out var property))
        {
            warnings.Add($"#:property {property} 已忽略：宿主固定 net10.0 / C# Latest，不读取 MSBuild 属性。");
            return;
        }

        if (TryArgument(line, Project, out var project))
        {
            warnings.Add($"#:project {project} 已忽略：请先编译被引用项目，并在查询头部写 <Reference>。");
            return;
        }

        warnings.Add($"未识别的 #: 指令，已忽略：{line}");
    }

    private static bool TryArgument(string line, string directive, out string argument)
    {
        argument = string.Empty;
        if (!line.StartsWith(directive, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // 防止 #:packages 被当成 #:package。
        if (line.Length > directive.Length && !char.IsWhiteSpace(line[directive.Length]))
        {
            return false;
        }

        argument = TrimComment(line[directive.Length..].Trim());
        return true;
    }

    /// <summary>指令值允许跟行尾注释，例如 <c>#:package Foo@1.0.0 // 固定版本</c>。</summary>
    private static string TrimComment(string value)
    {
        var comment = value.IndexOf("//", StringComparison.Ordinal);
        return comment < 0 ? value : value[..comment].Trim();
    }
}
