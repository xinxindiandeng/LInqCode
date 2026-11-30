using System.Collections.Immutable;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

internal static partial class SymbolCompletionBuilder
{
    // 展示文本与继承判定：列表里显示什么、是否标注「继承自」。
    /// <summary>特性位置省掉 <c>Attribute</c> 后缀，与手写 <c>[Obsolete]</c> 的写法一致。</summary>
    private static string DisplayNameOf(ISymbol symbol, CompletionTarget target)
    {
        const string suffix = "Attribute";
        return target == CompletionTarget.Attribute &&
               symbol.Name.Length > suffix.Length &&
               symbol.Name.EndsWith(suffix, StringComparison.Ordinal)
            ? symbol.Name[..^suffix.Length]
            : symbol.Name;
    }

    private static bool IsInherited(ISymbol symbol, ISymbol? container) =>
        symbol.ContainingType is not null &&
        container is not null &&
        !SymbolEqualityComparer.Default.Equals(symbol.ContainingType, container);
}
