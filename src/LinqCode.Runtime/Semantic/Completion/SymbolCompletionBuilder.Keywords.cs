using System.Collections.Immutable;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

internal static partial class SymbolCompletionBuilder
{
    // 上下文关键字：表达式/类型/指令位置各给一组。
    private static IEnumerable<string> KeywordsFor(CompletionTarget target) => target switch
    {
        CompletionTarget.Expression => ExpressionKeywords,
        CompletionTarget.Type => TypeKeywords,
        CompletionTarget.Directive => DirectiveKeywords,
        _ => Array.Empty<string>(),
    };
}
