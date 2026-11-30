using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class MetadataDeclarationWriter
{
    // 类型级头部：类/结构/接口/记录/委托的声明头与种类关键字。
    // ---- 类型头 ----

    private static string TypeHeader(INamedTypeSymbol type)
    {
        var builder = new StringBuilder();
        builder.Append(TypeModifiers(type)).Append(KindKeyword(type)).Append(' ').Append(type.Name);
        builder.Append(TypeParameters(type));

        var bases = new List<string>();
        if (type.TypeKind == TypeKind.Class &&
            type.BaseType is { TypeKind: not TypeKind.Error } baseType &&
            baseType.SpecialType != SpecialType.System_Object)
        {
            bases.Add(SymbolText.DeclarationType(baseType));
        }

        bases.AddRange(type.Interfaces.Select(SymbolText.DeclarationType));

        // 接口一多，这一行会顶出屏幕外（String 有 9 个），留前 4 个足够说明"它是什么"。
        if (bases.Count > 4)
        {
            bases = bases.Take(4).ToList();
            bases.Add("…");
        }

        if (bases.Count > 0)
        {
            builder.Append(" : ").Append(string.Join(", ", bases));
        }

        return builder.ToString();
    }

    private static string DelegateHeader(INamedTypeSymbol type, IMethodSymbol invoke) =>
        $"{Accessibility(type)}delegate {ReturnType(invoke)} {type.Name}{TypeParameters(type)}({Parameters(invoke)})";

    private static string TypeModifiers(INamedTypeSymbol type)
    {
        var builder = new StringBuilder();
        builder.Append(Accessibility(type));

        if (type.IsStatic)
        {
            builder.Append("static ");
        }
        else if (type.TypeKind == TypeKind.Class)
        {
            if (type.IsAbstract)
            {
                builder.Append("abstract ");
            }
            else if (type.IsSealed)
            {
                builder.Append("sealed ");
            }
        }

        if (type is { IsReadOnly: true, TypeKind: TypeKind.Struct })
        {
            builder.Append("readonly ");
        }

        if (type.IsRefLikeType)
        {
            builder.Append("ref ");
        }

        return builder.ToString();
    }

    private static string KindKeyword(INamedTypeSymbol type)
    {
        if (type.IsRecord)
        {
            return type.TypeKind == TypeKind.Struct ? "record struct" : "record";
        }

        return type.TypeKind switch
        {
            TypeKind.Class => "class",
            TypeKind.Struct => "struct",
            TypeKind.Interface => "interface",
            TypeKind.Enum => "enum",
            TypeKind.Delegate => "delegate",
            _ => "type",
        };
    }
}
