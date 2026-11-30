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
    private IReadOnlyList<CompletionItem> GetCompletions(
        DocumentSnapshot snapshot,
        int caret,
        CompletionMode mode,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        caret = Math.Clamp(caret, 0, code.Length);

        var prefixStart = caret;
        while (prefixStart > 0 && IsIdentifierPart(code[prefixStart - 1]))
        {
            prefixStart--;
        }

        var prefix = code[prefixStart..caret];
        var position = ToGenerated(context, caret);
        var root = context.Tree.GetRoot(cancellationToken);

        var completionContext = CompletionContextAnalyzer.Analyze(root, position, prefix, prefixStart);
        if (completionContext.Suppressed)
        {
            return Array.Empty<CompletionItem>();
        }

        var model = context.Compilation.GetSemanticModel(context.Tree);
        return SymbolCompletionBuilder.Build(model, position, completionContext, caret, mode, cancellationToken);
    }

    /// <summary>参数提示：光标在实参列表里时给出"当前这一位要什么类型"。</summary>
    private SignatureHelp GetSignatureHelp(DocumentSnapshot snapshot, int caret, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return SignatureHelp.Empty;
        }

        caret = Math.Clamp(caret, 0, code.Length);
        var model = context.Compilation.GetSemanticModel(context.Tree);
        return SignatureHelpBuilder.Build(model, ToGenerated(context, caret), context.CodeStart, cancellationToken);
    }

    private static bool IsIdentifierPart(char value) =>
        char.IsLetterOrDigit(value) || value == '_' || value == '@';
}
