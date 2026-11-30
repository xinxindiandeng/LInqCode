using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class MetadataDeclarationWriter
{
    // 成员枚举与筛选：决定哪些成员进声明、按什么次序、写枚举成员体。
    /// <summary>类型体内：枚举列成员，其余列成员声明；返回是否发生了截断。</summary>
    private static bool WriteBody(
        StringBuilder builder,
        INamedTypeSymbol type,
        ISymbol? focus,
        int indent,
        List<DeclarationAnchor> anchors)
    {
        if (type.TypeKind == TypeKind.Enum)
        {
            WriteEnumMembers(builder, type, indent, anchors);
            return false;
        }

        if (focus is not null)
        {
            // 聚焦成员这一行不自锚：点它只会得到同一份内容，白白在导航栈里多压一层。
            if (DeclarationOf(focus) is { } single)
            {
                AppendLine(builder, indent, single);
            }

            AppendLine(builder, indent, "// …（只显示当前符号；把光标移到类型名上可查看该类型的全部成员）");
            return false;
        }

        var all = OrderedMembers(type).ToList();
        var members = all.Take(MaxMembers).ToList();
        var trimmed = all.Count > MaxMembers;

        foreach (var member in members)
        {
            if (DeclarationOf(member) is { } text)
            {
                AppendAnchor(builder, indent, text, member, anchors);
            }
        }

        if (trimmed)
        {
            AppendLine(builder, indent, $"// …成员过多，已省略其余 {all.Count - MaxMembers} 个");
        }

        return trimmed;
    }

    private static void WriteEnumMembers(
        StringBuilder builder,
        INamedTypeSymbol type,
        int indent,
        List<DeclarationAnchor> anchors)
    {
        var fields = type.GetMembers()
            .OfType<IFieldSymbol>()
            .Where(field => !field.IsImplicitlyDeclared && field.HasConstantValue)
            .ToList();

        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var value = field.ConstantValue is null ? string.Empty : $" = {Literal(field.ConstantValue)}";
            var comma = index == fields.Count - 1 ? string.Empty : ",";
            AppendAnchor(builder, indent, $"{field.Name}{value}{comma}", field, anchors);
        }
    }

    /// <summary>按"嵌套类型 / 常量 / 字段 / 构造 / 属性 / 事件 / 方法 / 运算符"分组，组内按名字。</summary>
    private static IEnumerable<ISymbol> OrderedMembers(INamedTypeSymbol type) =>
        type.GetMembers()
            .Where(Keep)
            .OrderBy(Rank)
            .ThenBy(member => member.Name, StringComparer.Ordinal);

    private static int Rank(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol => 0,
        IFieldSymbol { IsConst: true } => 1,
        IFieldSymbol => 2,
        IMethodSymbol { MethodKind: MethodKind.Constructor } => 3,
        IPropertySymbol { IsIndexer: false } => 4,
        IPropertySymbol => 5,
        IEventSymbol => 6,
        IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } => 8,
        IMethodSymbol => 7,
        _ => 9,
    };

    /// <summary>过滤掉"编译器造出来的东西"：访问器、后备字段、匿名类型成员等。</summary>
    private static bool Keep(ISymbol symbol)
    {
        if (symbol.IsImplicitlyDeclared)
        {
            return false;
        }

        // 属性/事件的访问器会以 get_X / add_X 的形式混进成员表，它们的声明已经由属性本身表达。
        if (symbol is IMethodSymbol method &&
            method.MethodKind is MethodKind.PropertyGet or MethodKind.PropertySet
                or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise)
        {
            return false;
        }

        // 名字里带尖括号的是编译器生成的（record 的 Clone、匿名类型的成员等）。
        return !symbol.Name.StartsWith('<');
    }
}
