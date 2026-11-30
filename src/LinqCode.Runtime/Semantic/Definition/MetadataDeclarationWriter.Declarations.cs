using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class MetadataDeclarationWriter
{
    // 单成员声明文本：字段/属性/方法签名与形参列表。签名与形参必须同片，改格式化选项要一起看。
    /// <summary>单个成员的一行声明；无法表达时返回 null（宁可漏一行，也不要输出半截语法）。</summary>
    private static string? DeclarationOf(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol nested => $"{TypeModifiers(nested)}{KindKeyword(nested)} {nested.Name} {{ }}",
        IFieldSymbol field => FieldDeclaration(field),
        IMethodSymbol { MethodKind: MethodKind.Constructor } constructor =>
            $"{Accessibility(constructor)}{SignatureOf(constructor)}",
        IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } op =>
            $"{MethodModifiers(op)}{ReturnType(op)} operator {OperatorToken(op)}({Parameters(op)})",
        IMethodSymbol method => $"{MethodModifiers(method)}{ReturnType(method)} {SignatureOf(method)};",
        IPropertySymbol property => PropertyDeclaration(property),
        IEventSymbol @event =>
            $"{Accessibility(@event)}{Static(@event)}event {SymbolText.DeclarationType(@event.Type)} {@event.Name};",
        _ => null,
    };

    private static string FieldDeclaration(IFieldSymbol field)
    {
        if (field.IsConst)
        {
            var value = field.ConstantValue is { } constant ? $" = {Literal(constant)}" : string.Empty;
            return $"{Accessibility(field)} const {SymbolText.DeclarationType(field.Type)} {field.Name}{value};";
        }

        var prefix = $"{Accessibility(field)}{Static(field)}{ReadOnly(field)}{Volatile(field)}";
        return $"{prefix}{SymbolText.DeclarationType(field.Type)} {field.Name};";
    }

    private static string PropertyDeclaration(IPropertySymbol property)
    {
        var accessors = property.IsReadOnly && property.IsWriteOnly
            ? "{ }"
            : property.IsReadOnly
                ? "{ get; }"
                : property.IsWriteOnly
                    ? "{ set; }"
                    : "{ get; set; }";

        // 索引器在元数据里叫 Item，源码写法是 this[...]。
        var name = property.IsIndexer
            ? $"this[{string.Join(", ", property.Parameters.Select(SymbolText.ParameterLabel))}]"
            : property.Name;

        var modifiers = $"{Accessibility(property)}{Static(property)}{AbstractVirtual(property)}";
        return $"{modifiers}{SymbolText.DeclarationType(property.Type)} {name} {accessors}";
    }

    private static string SignatureOf(IMethodSymbol method)
    {
        var name = method.MethodKind == MethodKind.Constructor
            ? method.ContainingType.Name
            : method.Name + TypeParameters(method);
        return $"{name}({Parameters(method)})";
    }

    private static string Parameters(IMethodSymbol method) =>
        string.Join(", ", method.Parameters.Select(SymbolText.ParameterLabel));

    private static string ReturnType(IMethodSymbol method) =>
        method.ReturnsVoid ? "void" : SymbolText.DeclarationType(method.ReturnType);

    private static string TypeParameters(IMethodSymbol method) =>
        method.TypeParameters.Length == 0
            ? string.Empty
            : $"<{string.Join(", ", method.TypeParameters.Select(parameter => parameter.Name))}>";

    private static string TypeParameters(INamedTypeSymbol type) =>
        type.TypeParameters.Length == 0
            ? string.Empty
            : $"<{string.Join(", ", type.TypeParameters.Select(parameter => parameter.Name))}>";
}
