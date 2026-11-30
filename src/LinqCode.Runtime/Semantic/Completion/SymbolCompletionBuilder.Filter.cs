using System.Collections.Immutable;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

internal static partial class SymbolCompletionBuilder
{
    // 过滤：可补全判定、源码内声明、EditorBrowsable(Never)、Obsolete(error)。
    private static bool IsCompletable(ISymbol symbol)
    {
        if (!symbol.CanBeReferencedByName || string.IsNullOrEmpty(symbol.Name))
        {
            return false;
        }

        if (symbol.Name.StartsWith('<') || symbol.Name.StartsWith('.'))
        {
            return false;
        }

        if (symbol is IMethodSymbol { MethodKind: not (MethodKind.Ordinary or MethodKind.ReducedExtension or MethodKind.LocalFunction) })
        {
            return false;
        }

        if (symbol is ITypeSymbol { TypeKind: TypeKind.Error or TypeKind.Array or TypeKind.Pointer or TypeKind.FunctionPointer })
        {
            return false;
        }

        // [EditorBrowsable(Never)] 与 [Obsolete(error: true)] 对用户没有意义；
        // 但当前脚本自己声明的符号即使打了标记也要给出来，否则用户看不到自己刚写的东西。
        if (!IsDeclaredInSource(symbol) && HasEditorBrowsableNever(symbol))
        {
            return false;
        }

        return !HasObsoleteError(symbol);
    }

    private static bool IsDeclaredInSource(ISymbol symbol) =>
        symbol.Locations.Any(location => location.IsInSource);

    private static bool HasEditorBrowsableNever(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
        attribute.AttributeClass?.ToDisplayString() == "System.ComponentModel.EditorBrowsableAttribute" &&
        attribute.ConstructorArguments.Length == 1 &&
        attribute.ConstructorArguments[0].Value is 1);

    private static bool HasObsoleteError(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
        attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute" &&
        attribute.ConstructorArguments.Length >= 2 &&
        attribute.ConstructorArguments[1].Value is true);
}
