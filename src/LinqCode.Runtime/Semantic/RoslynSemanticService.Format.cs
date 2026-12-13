using System.Text;
using System.Xml;
using System.Xml.Linq;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Semantic.Completion;
using LinqCode.Runtime.Semantic.Definition;
using LinqCode.Runtime.Semantic.Signature;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic;

public sealed partial class RoslynSemanticService
{
    private async Task<IReadOnlyList<TextEdit>> FormatAsyncCore(
        DocumentSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return Array.Empty<TextEdit>();
        }

        var document = CreateWorkspaceDocument(context);
        var formatted = await Formatter.FormatAsync(document, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var text = (await formatted.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
        var formattedCode = ExtractUserCode(text);

        // 指令行（#: 与内联 #r）在生成源码里被等长空格覆盖，Formatter 还会顺手清掉行尾空白：
        // 直接拿格式化结果和原文比，差异会从指令行开始，一次「格式化」就把指令抹掉。
        // 所以先把第一行代码之前的指令行贴回格式化结果，再与原文比较、求差异。
        var stripped = NuGetInlineDirectives.Strip(FileBasedAppDirectives.StripDirectives(code));
        var originalLines = SplitLines(code);
        var strippedLines = SplitLines(stripped);
        var formattedLines = SplitLines(formattedCode);
        var directives = FindDirectiveLines(code, stripped, originalLines, strippedLines);
        if (directives.Exists(line => line.AfterCode))
        {
            // ponytail: 代码之后的内联 #r 极少见，行结构也可能被 Formatter 改过；
            // 这种文档直接放弃格式化，避免把指令改成空格（数据丢失）。真需要时再按语法树映射。
            return Array.Empty<TextEdit>();
        }

        formattedCode = RestoreDirectiveLines(code, formattedCode, directives, originalLines, formattedLines);

        if (string.Equals(formattedCode, code, StringComparison.Ordinal))
        {
            return Array.Empty<TextEdit>();
        }

        var shared = Math.Min(formattedCode.Length, code.Length);
        var prefix = 0;
        while (prefix < shared && formattedCode[prefix] == code[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < shared - prefix &&
               formattedCode[formattedCode.Length - 1 - suffix] == code[code.Length - 1 - suffix])
        {
            suffix++;
        }

        return new[]
        {
            new TextEdit(
                prefix,
                code.Length - prefix - suffix,
                formattedCode[prefix..(formattedCode.Length - suffix)]),
        };
    }

    /// <summary>指令行：行首偏移、行尾（不含换行）偏移、是否位于第一行代码之后。</summary>
    private readonly record struct DirectiveLine(int Line, int Start, int End, bool AfterCode);

    private static List<DirectiveLine> FindDirectiveLines(
        string code,
        string stripped,
        List<LineSpan> originalLines,
        List<LineSpan> strippedLines)
    {
        var directives = new List<DirectiveLine>();
        var codeSeen = false;
        for (var index = 0; index < originalLines.Count && index < strippedLines.Count; index++)
        {
            var strippedLine = stripped[strippedLines[index].Start..strippedLines[index].TextEnd];
            if (string.IsNullOrWhiteSpace(strippedLine))
            {
                var originalLine = code[originalLines[index].Start..originalLines[index].TextEnd];
                if (!string.Equals(originalLine, strippedLine, StringComparison.Ordinal))
                {
                    directives.Add(new DirectiveLine(index, originalLines[index].Start, originalLines[index].TextEnd, codeSeen));
                }

                continue;
            }

            codeSeen = true;
        }

        return directives;
    }

    /// <summary>把格式化结果里对应行的空白换回原指令文本；行错位（该行已被填上内容）就放弃还原。</summary>
    private static string RestoreDirectiveLines(
        string code,
        string formattedCode,
        List<DirectiveLine> directives,
        List<LineSpan> originalLines,
        List<LineSpan> formattedLines)
    {
        var replacements = new List<(int Start, int Length, string Text)>();
        foreach (var directive in directives)
        {
            if (directive.Line >= formattedLines.Count)
            {
                break;
            }

            var formattedLine = formattedCode[formattedLines[directive.Line].Start..formattedLines[directive.Line].TextEnd];
            if (!string.IsNullOrWhiteSpace(formattedLine))
            {
                return formattedCode;
            }

            var originalLine = code[originalLines[directive.Line].Start..originalLines[directive.Line].TextEnd];
            replacements.Add((formattedLines[directive.Line].Start, formattedLine.Length, originalLine));
        }

        if (replacements.Count == 0)
        {
            return formattedCode;
        }

        var builder = new StringBuilder(formattedCode);
        foreach (var replacement in replacements.OrderByDescending(item => item.Start))
        {
            builder.Remove(replacement.Start, replacement.Length);
            builder.Insert(replacement.Start, replacement.Text);
        }

        return builder.ToString();
    }

    private readonly record struct LineSpan(int Start, int TextEnd);

    /// <summary>按 <c>\n</c> 切行，行尾的 <c>\r</c> 不算正文。</summary>
    private static List<LineSpan> SplitLines(string text)
    {
        var lines = new List<LineSpan>();
        var start = 0;
        while (true)
        {
            var newline = text.IndexOf('\n', start);
            var end = newline < 0 ? text.Length : newline;
            var textEnd = end > start && text[end - 1] == '\r' ? end - 1 : end;
            lines.Add(new LineSpan(start, textEnd));
            if (newline < 0)
            {
                break;
            }

            start = newline + 1;
        }

        return lines;
    }

    private static string ExtractUserCode(string generated)
    {
        var start = FindCodeStart(generated);
        var end = generated.IndexOf("#line default", start, StringComparison.Ordinal);
        if (end < 0)
        {
            return generated[start..];
        }

        var lineStart = generated.LastIndexOf('\n', Math.Max(0, end - 1)) + 1;
        if (lineStart > start)
        {
            end = lineStart;
        }

        var region = generated[start..end];
        if (region.EndsWith("\r\n", StringComparison.Ordinal))
        {
            return region[..^2];
        }

        return region.EndsWith('\n') ? region[..^1] : region;
    }
}
