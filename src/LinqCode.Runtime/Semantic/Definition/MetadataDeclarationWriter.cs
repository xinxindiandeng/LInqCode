using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

/// <summary>
/// 把元数据里的符号写成一份可读的 C# 声明骨架（"查看定义"在没有源码时的呈现）。
/// </summary>
/// <remarks>
/// 【为什么要自己写，而不是引反编译器】dnSpy 的核心是 ILSpy 反编译器，能把 IL 还原成方法体。
/// 那套东西会把整套反编译管线（IL 读取、控制流重建、表达式还原）带进来，代价远大于收益——
/// 用户查 <c>string.Trim</c> 时真正想知道的是"它有几个重载、参数与返回类型是什么"，
/// 这些信息符号模型里就有，不需要方法体。所以这里生成的是**声明**而非实现。
/// <para>
/// 【关键取舍】不做"完整还原"：泛型约束、特性、ref struct 的细节都只保留能一眼看懂的部分。
/// 目标读者是"想知道这个 API 怎么用"的人，不是要验证程序集完整性的人。
/// </para>
/// <para>
/// 成员按类别分组（嵌套类型 → 常量 → 字段 → 构造 → 属性 → 事件 → 方法 → 运算符），
/// 组内按名字排序：查 API 时的心理模型是"先找属性还是先找方法"，而不是"哪个成员先声明"。
/// </para>
/// </remarks>
internal static class MetadataDeclarationWriter
{
    /// <summary>成员数上限：像 <c>System.String</c> 这类类型有 200+ 成员，全列会把窗口撑爆。</summary>
    private const int MaxMembers = 220;

    private static readonly SymbolDisplayFormat TitleFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    /// <summary>写出一份声明骨架；<c>Trimmed</c> 表示成员被截断，<c>Anchors</c> 是可点击的片段。</summary>
    public static (string Text, bool Trimmed, IReadOnlyList<DeclarationAnchor> Anchors) Write(ISymbol symbol)
    {
        var type = symbol as INamedTypeSymbol ?? symbol.ContainingType;
        if (type is null)
        {
            return (symbol.ToDisplayString(TitleFormat), false, Array.Empty<DeclarationAnchor>());
        }

        // 构造泛型（List<int>）的成员与接口都已经把 T 换成了实际类型参数，
        // 而声明骨架要回答的是"这一类长什么样"——统一退回原始定义（List<T>），
        // 否则用户会看到 List<int> 的声明里写着 IList<int>，像是"这个类只服务 int"。
        var definition = type.OriginalDefinition;

        // 目标是成员时只写它自己：用户按 F12 落在 Trim 上，最关心的是"这一条重载"，
        // 不是整个 String 的 200 个成员。想通览类型可以直接把光标放到类型名上再按一次。
        var focus = symbol is INamedTypeSymbol ? null : symbol.OriginalDefinition;

        var builder = new StringBuilder();
        var anchors = new List<DeclarationAnchor>();
        var indent = 0;

        // 逐级开括号会写成 namespace System { namespace Collections { … } }——
        // 那是语言允许但没人这么写的形态，合成点分写更接近真实源码。
        var namespaces = NamespaceChain(definition);
        if (namespaces.Count > 0)
        {
            AppendLine(builder, indent, $"namespace {NamespaceName(namespaces)}");
            AppendLine(builder, indent, "{");
            indent++;
        }

        var chain = TypeChain(definition);
        var opened = 0;
        var isDelegate = definition.TypeKind == TypeKind.Delegate;

        for (var index = 0; index < chain.Count; index++)
        {
            var level = chain[index];
            if (level.TypeKind == TypeKind.Delegate && level.DelegateInvokeMethod is { } invoke)
            {
                // 委托没有"类体"：一行写完，不再开块。
                AppendLine(builder, indent, $"{DelegateHeader(level, invoke)};");
                break;
            }

            var header = TypeHeader(level);
            var headerStart = builder.Length + (indent * 4);
            AppendLine(builder, indent, header);

            // 只有"聚焦到某个成员"时类型头才值得点：点它从"这一条重载"退回"整个类型的成员"。
            // 看类型本身时它就是当前页，链接会指向自己——那种自指链接只会让人以为点错了。
            if (focus is not null && index == chain.Count - 1)
            {
                AddAnchor(anchors, headerStart, header, level, $"查看 {level.Name} 的全部成员");
            }

            AppendLine(builder, indent, "{");
            indent++;
            opened++;
        }

        var trimmed = !isDelegate && WriteBody(builder, definition, focus, indent, anchors);

        for (var index = 0; index < opened; index++)
        {
            indent--;
            AppendLine(builder, indent, "}");
        }

        if (namespaces.Count > 0)
        {
            indent--;
            AppendLine(builder, indent, "}");
        }

        return (builder.ToString().TrimEnd(), trimmed, anchors);
    }

    /// <summary>标题：类型给全名，成员给"类型全名.成员名"（不拼参数表，太长）。</summary>
    public static string TitleOf(ISymbol symbol)
    {
        if (symbol is INamedTypeSymbol type)
        {
            return type.OriginalDefinition.ToDisplayString(TitleFormat);
        }

        var container = symbol.ContainingType;
        return container is null
            ? symbol.Name
            : $"{container.OriginalDefinition.ToDisplayString(TitleFormat)}.{symbol.Name}";
    }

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

    /// <summary>运算符的源码写法；认不出来的（<c>op_CheckedAddition</c> 之类）退回元数据名。</summary>
    private static string OperatorToken(IMethodSymbol method) => method.Name switch
    {
        "op_Addition" => "+",
        "op_Subtraction" => "-",
        "op_Multiply" => "*",
        "op_Division" => "/",
        "op_Modulus" => "%",
        "op_UnaryNegation" => "-",
        "op_UnaryPlus" => "+",
        "op_Increment" => "++",
        "op_Decrement" => "--",
        "op_Equality" => "==",
        "op_Inequality" => "!=",
        "op_GreaterThan" => ">",
        "op_LessThan" => "<",
        "op_GreaterThanOrEqual" => ">=",
        "op_LessThanOrEqual" => "<=",
        "op_LogicalNot" => "!",
        "op_BitwiseAnd" => "&",
        "op_BitwiseOr" => "|",
        "op_ExclusiveOr" => "^",
        "op_LeftShift" => "<<",
        "op_RightShift" => ">>",
        "op_True" => "true",
        "op_False" => "false",
        "op_Implicit" => "implicit",
        "op_Explicit" => "explicit",
        _ => method.Name,
    };

    /// <summary>常量的字面量写法；枚举值在元数据里只剩数字，这里保持数字（不猜成员名）。</summary>
    private static string Literal(object? value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        bool flag => flag ? "true" : "false",
        char character => $"'{character}'",
        double number => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        float number => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
        decimal number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m",
        long number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L",
        ulong number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "UL",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "default",
    };

    private static void AppendLine(StringBuilder builder, int indent, string text)
    {
        builder.Append(' ', indent * 4).AppendLine(text);
    }

    // ---- 可点击片段（锚点） ----

    /// <summary>写一行成员声明，并登记它的可点击区间。</summary>
    /// <remarks>
    /// 起点要在 <see cref="AppendLine"/> **之前**算：缩进是这次追加才写进去的，
    /// 追加后再拿 <c>builder.Length</c> 就已经是行尾了。
    /// </remarks>
    private static void AppendAnchor(
        StringBuilder builder,
        int indent,
        string text,
        ISymbol symbol,
        List<DeclarationAnchor> anchors)
    {
        var start = builder.Length + (indent * 4);
        AppendLine(builder, indent, text);
        AddAnchor(anchors, start, text, symbol, HintOf(symbol));
    }

    /// <summary>登记一个锚点；拿不到文档注释 ID 的符号（极少数合成符号）直接跳过。</summary>
    private static void AddAnchor(
        List<DeclarationAnchor> anchors,
        int start,
        string text,
        ISymbol symbol,
        string hint)
    {
        if (DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition) is not { Length: > 0 } id)
        {
            return;
        }

        anchors.Add(new DeclarationAnchor(start, text.Length, id, TitleOf(symbol), hint));
    }

    /// <summary>悬停提示：把"点进去会看到什么"写清楚，比一句泛泛的"点击查看"有用。</summary>
    private static string HintOf(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol nested => $"查看嵌套类型 {nested.Name} 的成员",
        IMethodSymbol method => $"查看 {SignatureOf(method)}",
        IPropertySymbol or IFieldSymbol or IEventSymbol => $"查看 {symbol.Name} 的声明",
        _ => $"查看 {symbol.Name}",
    };

    /// <summary>命名空间的点分名字（不含 global）。</summary>
    private static string NamespaceName(List<INamespaceSymbol> chain) =>
        string.Join(".", chain.Select(ns => ns.Name));

    private static List<INamespaceSymbol> NamespaceChain(INamedTypeSymbol type)
    {
        var chain = new List<INamespaceSymbol>();
        for (var ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
        {
            chain.Insert(0, ns);
        }

        return chain;
    }

    /// <summary>类型链：[最外层 … 目标类型]，用于把嵌套类型包在它的外层类型里。</summary>
    private static List<INamedTypeSymbol> TypeChain(INamedTypeSymbol type)
    {
        var chain = new List<INamedTypeSymbol>();
        for (var current = type; current is not null; current = current.ContainingType)
        {
            chain.Insert(0, current);
        }

        return chain;
    }
}
