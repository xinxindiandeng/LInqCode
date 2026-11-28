using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic;

/// <summary>符号 → 界面文本的公共映射，补全与悬停共用，避免两处各写一遍分类规则。</summary>
internal static class SymbolText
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

    /// <summary>
    /// 声明骨架里用的类型写法：简名 + 关键字别名 + 可空注解。
    /// </summary>
    /// <remarks>
    /// 不能用 <see cref="ShortType"/>：<c>MinimallyQualifiedFormat</c> 不输出 <c>?</c>，
    /// 声明里 <c>string? value</c> 会写成 <c>string value</c>——那是"另一个签名"，看定义的人会被误导。
    /// 也不带命名空间：声明骨架里满屏 <c>System.Collections.Generic.List&lt;int&gt;</c> 反而更难读。
    /// </remarks>
    private static readonly SymbolDisplayFormat DeclarationTypeFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    /// <summary>声明骨架里的类型名（带可空注解）。</summary>
    public static string DeclarationType(ITypeSymbol type) => type.ToDisplayString(DeclarationTypeFormat);

    /// <summary>形参的完整写法：修饰符 + 类型 + 名字 + 默认值。补全参数提示与声明骨架共用。</summary>
    public static string ParameterLabel(IParameterSymbol parameter)
    {
        var builder = new System.Text.StringBuilder();
        if (parameter.IsParams)
        {
            builder.Append("params ");
        }
        else
        {
            switch (parameter.RefKind)
            {
                case RefKind.Ref:
                    builder.Append("ref ");
                    break;
                case RefKind.Out:
                    builder.Append("out ");
                    break;
                case RefKind.In:
                    builder.Append("in ");
                    break;
                case RefKind.RefReadOnlyParameter:
                    builder.Append("ref readonly ");
                    break;
            }
        }

        builder.Append(DeclarationType(parameter.Type)).Append(' ').Append(parameter.Name);
        if (parameter.HasExplicitDefaultValue)
        {
            builder.Append(" = ").Append(DefaultValueText(parameter));
        }

        return builder.ToString();
    }

    /// <summary>默认值的字面量写法；枚举成员尽量写回名字而不是原始数字。</summary>
    private static string DefaultValueText(IParameterSymbol parameter)
    {
        var value = parameter.ExplicitDefaultValue;
        switch (value)
        {
            case null:
                return "null";
            case string text:
                return $"\"{text}\"";
            case bool flag:
                return flag ? "true" : "false";
            case char character:
                return $"'{character}'";
        }

        if (parameter.Type.TypeKind == TypeKind.Enum)
        {
            foreach (var member in parameter.Type.GetMembers().OfType<IFieldSymbol>())
            {
                if (member.HasConstantValue && Equals(member.ConstantValue, value))
                {
                    return member.Name;
                }
            }
        }

        return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "default";
    }

    /// <summary>取 XML 文档注释里的 <c>&lt;summary&gt;</c>，压成单行。</summary>
    public static string? ExtractSummary(ISymbol symbol)
    {
        var root = LoadDocumentation(symbol);
        return root?.Element("summary") is { } summary ? Flatten(summary.Value) : null;
    }

    /// <summary>
    /// 取 <c>&lt;param name="x"&gt;</c> 的说明，按形参名索引。
    /// </summary>
    /// <remarks>
    /// 形参自己的 <see cref="ISymbol.GetDocumentationCommentXml"/> 是空的——注释写在**方法**上，
    /// 所以必须解析方法的 XML 再按 name 匹配。一次解析返回整张表，避免每个形参各解析一遍。
    /// </remarks>
    public static IReadOnlyDictionary<string, string> ExtractParameterDocs(ISymbol symbol)
    {
        var root = LoadDocumentation(symbol);
        if (root is null)
        {
            return EmptyParameters;
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var parameter in root.Elements("param"))
        {
            var name = parameter.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (Flatten(parameter.Value) is { } text)
            {
                result[name] = text;
            }
        }

        return result;
    }

    private static readonly IReadOnlyDictionary<string, string> EmptyParameters =
        new Dictionary<string, string>(0);

    private static XElement? LoadDocumentation(ISymbol symbol)
    {
        string? xml;
        try
        {
            xml = symbol.GetDocumentationCommentXml();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 引用程序集的 xml 可能被占用/损坏；悬停不该因为读不到注释就整个失败。
            return null;
        }

        if (string.IsNullOrWhiteSpace(xml))
        {
            return null;
        }

        try
        {
            return XElement.Parse(xml);
        }
        catch (XmlException)
        {
            // 注释没写完（比如正在敲 `<summary>…`）时 XML 就是坏的，当作没有注释。
            return null;
        }
    }

    /// <summary>把多行注释压成单行，并去掉 XML 折叠留下的多余空白。</summary>
    private static string? Flatten(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>完整签名（用于补全项的说明面板与悬停文本）。</summary>
    public static string Signature(ISymbol symbol) =>
        symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

    /// <summary>
    /// 悬停首行文本：类型给"带命名空间的完整名"，成员给"返回类型 + 所属类型.成员(参数)"。
    /// </summary>
    /// <remarks>
    /// 不能用 <see cref="Signature"/>：那是补全列表用的最短写法（<c>MinimallyQualifiedFormat</c>），
    /// 悬停时看到 <c>List&lt;int&gt;</c> 无法判断是 <c>System.Collections.Generic.List</c> 还是别的同名类型。
    /// 也不能用默认的 <c>CSharpErrorMessageFormat</c>：它把命名空间重复一遍（<c>void System.Console.WriteLine</c>），
    /// 而命名空间已经写在页脚了。
    /// </remarks>
    public static string QuickInfoText(ISymbol symbol) => symbol switch
    {
        INamespaceSymbol space => space.ToDisplayString() is { Length: > 0 } name ? name : "(全局命名空间)",
        INamedTypeSymbol type => type.ToDisplayString(QuickInfoTypeFormat),
        // 局部变量/形参/类型参数没有"所属类型"可写，带上合成类的名字只会误导。
        ILocalSymbol local => $"{DeclarationType(local.Type)} {local.Name}",
        IParameterSymbol parameter => ParameterLabel(parameter),
        ITypeParameterSymbol typeParameter => typeParameter.Name,
        _ => symbol.ToDisplayString(QuickInfoMemberFormat),
    };

    /// <summary>符号的完整名（类型 = 命名空间 + 类型名；成员 = 所属类型 + 成员名）。</summary>
    public static string? QualifiedName(ISymbol symbol) => symbol switch
    {
        INamespaceSymbol space => space.ToDisplayString(),
        INamedTypeSymbol type => type.ToDisplayString(QuickInfoTypeFormat),
        _ when symbol.ContainingType is { } container =>
            $"{container.ToDisplayString(QuickInfoTypeFormat)}.{symbol.Name}",
        _ => symbol.Name,
    };

    /// <summary>页脚第一段：类型给命名空间，成员给声明它的类型。</summary>
    public static string? Container(ISymbol symbol) => symbol switch
    {
        INamespaceSymbol => null,
        INamedTypeSymbol type => NamespaceOf(type),
        _ => symbol.ContainingType?.ToDisplayString(QuickInfoTypeFormat),
    };

    private static string? NamespaceOf(INamedTypeSymbol type)
    {
        var space = type.ContainingNamespace;
        if (space is null || space.IsGlobalNamespace)
        {
            return null;
        }

        return space.ToDisplayString();
    }

    private static readonly SymbolDisplayFormat QuickInfoTypeFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat QuickInfoMemberFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType
            | SymbolDisplayMemberOptions.IncludeParameters
            | SymbolDisplayMemberOptions.IncludeType,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType
            | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeDefaultValue
            | SymbolDisplayParameterOptions.IncludeParamsRefOut
            | SymbolDisplayParameterOptions.IncludeExtensionThis,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
}
