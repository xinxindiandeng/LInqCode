using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic;

/// <summary>符号 → 界面文本的公共映射，补全与悬停共用，避免两处各写一遍分类规则。</summary>
internal static partial class SymbolText
{
    /// <summary>中文界面用的符号分类名（与 <c>CompletionItem.Kind</c> 一致，界面据此选图标）。</summary>
    public static string KindName(ISymbol symbol) => symbol switch
    {
        INamespaceSymbol => "Namespace",
        INamedTypeSymbol named => named.TypeKind switch
        {
            TypeKind.Class => "Class",
            TypeKind.Interface => "Interface",
            TypeKind.Struct => "Struct",
            TypeKind.Enum => "Enum",
            TypeKind.Delegate => "Delegate",
            TypeKind.Array => "Type",
            _ => "Type",
        },
        IMethodSymbol { MethodKind: MethodKind.Constructor } => "Constructor",
        IMethodSymbol { MethodKind: MethodKind.LocalFunction } => "LocalFunction",
        IMethodSymbol => "Method",
        IPropertySymbol => "Property",
        IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => "EnumMember",
        IFieldSymbol => "Field",
        IEventSymbol => "Event",
        ILocalSymbol => "Local",
        IParameterSymbol => "Parameter",
        ITypeParameterSymbol => "TypeParameter",
        _ => symbol.Kind.ToString(),
    };

    /// <summary>同一名称不同类型的排序权重（越小越前）：局部变量最常用，命名空间最后。</summary>
    public static string SortKey(ISymbol symbol) => symbol.Kind switch
    {
        SymbolKind.Local or SymbolKind.Parameter => "1",
        SymbolKind.Field or SymbolKind.Property or SymbolKind.Event => "2",
        SymbolKind.Method => "3",
        SymbolKind.NamedType => "4",
        SymbolKind.Namespace => "5",
        _ => "6",
    };

    /// <summary>右侧提示：方法的返回类型 / 成员的类型；无意义时返回 null。</summary>
    public static string? TypeHint(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor } => null,
        IMethodSymbol method when method.ReturnsVoid => "void",
        IMethodSymbol method => ShortType(method.ReturnType),
        IPropertySymbol property => ShortType(property.Type),
        IFieldSymbol field => ShortType(field.Type),
        IEventSymbol @event => ShortType(@event.Type),
        ILocalSymbol local => ShortType(local.Type),
        IParameterSymbol parameter => ShortType(parameter.Type),
        _ => null,
    };

    /// <summary>成员所属类型（补全列表里用来区分同名成员来自哪个类型）。</summary>
    public static string? ContainerHint(ISymbol symbol)
    {
        var container = symbol.ContainingType;
        return container is null ? null : ShortType(container);
    }

    public static string ShortType(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
}
