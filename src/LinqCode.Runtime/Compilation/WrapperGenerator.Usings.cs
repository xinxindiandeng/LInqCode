using System.Text;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

// 头指令（QueryHeader）到 using 列表的翻译，含默认清单、排除清单与去重。
public static partial class WrapperGenerator
{
    internal static string BuildUsings(QueryHeader header)
    {
        var builder = new StringBuilder();
        // 排除清单先建好：用户写 <RemoveNamespace>System.Xml</RemoveNamespace> 的意思是
        // 「别默认给我引这个」，默认清单与显式清单都要过一遍，否则删不掉还多一条重复 using。
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in header.RemoveNamespaces)
        {
            var trimmed = item.Trim();
            if (trimmed.Length > 0)
            {
                removed.Add(trimmed);
            }
        }

        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in DefaultUsings)
        {
            if (removed.Contains(item) || !emitted.Add(item))
            {
                continue;
            }

            builder.Append("using ").Append(item).AppendLine(";");
        }

        if (header.IncludeUncapsulator)
        {
            builder.AppendLine("using static LINQPad.DumpExtensions;");
        }

        foreach (var item in header.Namespaces)
        {
            var trimmed = item.Trim();
            // 重复的 using 会触发 CS0105；默认清单里已有的同理只保留一条。
            if (trimmed.Length == 0 || removed.Contains(trimmed) || !emitted.Add(trimmed))
            {
                continue;
            }

            builder.Append("using ").Append(trimmed).AppendLine(";");
        }

        return builder.ToString();
    }

    /// <summary>
    /// 把脚本正文顶部的 <c>using</c> 指令追加到目标缓冲区，跳过已经由 <paramref name="alreadyEmitted"/> 给出的那些。
    /// </summary>
    /// <remarks>
    /// 【为什么必须去重】旧 <c>.linq</c> 脚本第一行几乎必然是 <c>using LINQPad;</c>，
    /// 而默认清单里已经有它。重复的 using 指令本身只是 CS0105 警告，
    /// 但脚本编译把警告当错误（与本仓库其余编译一致），于是「最标准的那一行」反而让整段脚本编不过。
    /// <para>
    /// 键里连 <c>static</c> / <c>global</c> / 别名一起算：<c>using X;</c> 与 <c>using static X;</c>
    /// 是两个不同的指令，不能互相吞掉。
    /// </para>
    /// </remarks>
    internal static StringBuilder AppendUserUsings(
        StringBuilder target,
        IEnumerable<UsingDirectiveSyntax> directives,
        string alreadyEmitted)
    {
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in alreadyEmitted.Split('\n'))
        {
            var text = line.Trim().TrimEnd('\r');
            if (text.StartsWith("using ", StringComparison.Ordinal) && text.EndsWith(';'))
            {
                emitted.Add(KeyOf(text[6..^1]));
            }
        }

        foreach (var directive in directives)
        {
            var text = directive.WithoutTrivia().ToFullString().Trim();
            if (text.Length == 0)
            {
                continue;
            }

            var name = directive.Name?.ToString() ?? string.Empty;
            var key = directive.Alias is null
                ? KeyOf((directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) ? "static " : string.Empty) + name)
                : text;

            if (!emitted.Add(key))
            {
                continue;
            }

            target.AppendLine(text);
        }

        return target;
    }

    private static string KeyOf(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
