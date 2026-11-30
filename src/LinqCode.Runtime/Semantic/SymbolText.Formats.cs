using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic;

internal static partial class SymbolText
{
    // 三个 SymbolDisplayFormat 与其入口：声明类型、快速信息里的类型位、成员位。改格式必须同时看这三处。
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
