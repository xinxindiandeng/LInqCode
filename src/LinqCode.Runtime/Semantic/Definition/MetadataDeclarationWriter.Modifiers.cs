using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class MetadataDeclarationWriter
{
    // 修饰符与可访问性：方法与类型的方法修饰符串、属性抽象/虚、显式实现判定、static/readonly/volatile。
    // ---- 修饰符 ----

    private static string MethodModifiers(IMethodSymbol method)
    {
        var builder = new StringBuilder();
        builder.Append(Accessibility(method));
        builder.Append(Static(method));
        builder.Append(method.IsAbstract
            ? "abstract "
            : method.IsVirtual
                ? "virtual "
                : method.IsOverride
                    ? "override "
                    : string.Empty);

        if (method.IsSealed && method.IsOverride)
        {
            builder.Append("sealed ");
        }

        if (method.IsAsync)
        {
            builder.Append("async ");
        }

        if (method.IsExtern)
        {
            builder.Append("extern ");
        }

        return builder.ToString();
    }

    private static string AbstractVirtual(IPropertySymbol property) =>
        property.IsAbstract
            ? "abstract "
            : property.IsVirtual
                ? "virtual "
                : property.IsOverride
                    ? "override "
                    : string.Empty;

    private static string Accessibility(ISymbol symbol)
    {
        // 显式接口实现在元数据里标成 private，但源码里既不能也不需要写修饰符；
        // 名字本身已经带接口全名（System.Collections.ICollection.IsSynchronized），足够表达归属。
        if (IsExplicitImplementation(symbol))
        {
            return string.Empty;
        }

        return symbol.DeclaredAccessibility switch
        {
            Microsoft.CodeAnalysis.Accessibility.Public => "public ",
            Microsoft.CodeAnalysis.Accessibility.Internal => "internal ",
            Microsoft.CodeAnalysis.Accessibility.Protected => "protected ",
            Microsoft.CodeAnalysis.Accessibility.ProtectedOrInternal => "protected internal ",
            Microsoft.CodeAnalysis.Accessibility.ProtectedAndInternal => "private protected ",
            Microsoft.CodeAnalysis.Accessibility.Private => "private ",
            _ => string.Empty,
        };
    }

    /// <remarks>
    /// 不能用"名字里带点"判断：构造函数的 <c>Name</c> 是 <c>.ctor</c>，那样会把
    /// <c>public List()</c> 写成 <c>List()</c>（看起来像个非法声明）。
    /// </remarks>
    private static bool IsExplicitImplementation(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.ExplicitInterfaceImplementations.Length > 0,
        IPropertySymbol property => property.ExplicitInterfaceImplementations.Length > 0,
        IEventSymbol @event => @event.ExplicitInterfaceImplementations.Length > 0,
        _ => false,
    };

    private static string Static(ISymbol symbol) => symbol.IsStatic ? "static " : string.Empty;

    private static string ReadOnly(IFieldSymbol field) => field.IsReadOnly ? "readonly " : string.Empty;

    private static string Volatile(IFieldSymbol field) => field.IsVolatile ? "volatile " : string.Empty;
}
