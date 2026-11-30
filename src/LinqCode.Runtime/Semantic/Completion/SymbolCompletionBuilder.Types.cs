using System.Collections.Immutable;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

internal static partial class SymbolCompletionBuilder
{
    // 类型推断：符号的可用值类型、目标类型是否接受某符号、特性类型的可用性。
    /// <summary>候选"填进去以后的值"是什么类型；类型名、命名空间、void 方法没有值类型。</summary>
    /// <remarks>
    /// 泛型方法返回 null：返回类型里含它自己的类型参数（<c>Select</c> 返回 <c>IEnumerable&lt;TResult&gt;</c>），
    /// 与目标类型做转换判定会得到不可信的结论，宁可按"未知"处理，保持默认位置。
    /// </remarks>
    private static ITypeSymbol? ValueTypeOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { ReturnsVoid: true } => null,
        IMethodSymbol { IsGenericMethod: true } => null,
        IMethodSymbol method => Usable(method.ReturnType),
        IPropertySymbol property => Usable(property.Type),
        IFieldSymbol field => Usable(field.Type),
        IEventSymbol @event => Usable(@event.Type),
        ILocalSymbol local => Usable(local.Type),
        IParameterSymbol parameter => Usable(parameter.Type),
        _ => null,
    };

    /// <summary>错误类型参与转换判定会得到"看似兼容"的假阳性，直接当未知。</summary>
    private static ITypeSymbol? Usable(ITypeSymbol type) =>
        type.TypeKind is TypeKind.Error or TypeKind.Dynamic ? null : type;

    private static ImmutableArray<ITypeSymbol> TypesOf(ISymbol symbol) =>
        ValueTypeOf(symbol) is { } type
            ? ImmutableArray.Create(type)
            : ImmutableArray<ITypeSymbol>.Empty;

    private static bool Accepts(ISymbol symbol, CompletionTarget target) => target switch
    {
        // 类型位置允许命名空间（new System.Collections.Generic.List<int>() 这种全限定写法）。
        CompletionTarget.Type => symbol is INamedTypeSymbol or ITypeParameterSymbol or INamespaceSymbol,
        CompletionTarget.Namespace => symbol is INamespaceSymbol or INamedTypeSymbol,
        CompletionTarget.Attribute => symbol is INamedTypeSymbol type && IsAttribute(type),
        // 成员位置里混进命名空间没有意义（`x.System` 不合法），但 Roslyn 一般不会返回，这里不额外过滤。
        _ => true,
    };

    private static bool IsAttribute(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == "System.Attribute")
            {
                return true;
            }
        }

        return false;
    }
}
