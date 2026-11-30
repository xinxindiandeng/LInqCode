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
internal static partial class MetadataDeclarationWriter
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
}
