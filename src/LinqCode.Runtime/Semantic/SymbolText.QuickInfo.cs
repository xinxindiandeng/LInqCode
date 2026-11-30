using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic;

internal static partial class SymbolText
{
    // 快速信息：签名、悬停文本、限定名、所属容器、命名空间。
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
}
