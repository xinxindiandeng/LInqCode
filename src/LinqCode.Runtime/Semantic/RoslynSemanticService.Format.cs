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
        if (context.Document.Code.Length == 0)
        {
            return Array.Empty<TextEdit>();
        }

        var document = CreateWorkspaceDocument(context);
        var formatted = await Formatter.FormatAsync(document, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var text = (await formatted.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
        var formattedCode = ExtractUserCode(text);
        // 格式化比较要用剥离 #: 指令后的代码：指令行在生成源码里是等长空格，
        // 若拿原始文本比较，会把 #: 行当成"需要替换"的差异，格式化一下就丢了指令。
        var originalCode = FileBasedAppDirectives.StripDirectives(context.Document.Code);

        if (string.Equals(formattedCode, originalCode, StringComparison.Ordinal))
        {
            return Array.Empty<TextEdit>();
        }

        var shared = Math.Min(formattedCode.Length, originalCode.Length);
        var prefix = 0;
        while (prefix < shared && formattedCode[prefix] == originalCode[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < shared - prefix &&
               formattedCode[formattedCode.Length - 1 - suffix] == originalCode[originalCode.Length - 1 - suffix])
        {
            suffix++;
        }

        return new[]
        {
            new TextEdit(
                prefix,
                originalCode.Length - prefix - suffix,
                formattedCode[prefix..(formattedCode.Length - suffix)]),
        };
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
