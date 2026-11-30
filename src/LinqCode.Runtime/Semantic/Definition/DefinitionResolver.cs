using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Compilation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic.Definition;

/// <summary>
/// "转到定义"：把光标处的符号解析成源码位置（能跳过去）或声明骨架（只能看）。
/// </summary>
/// <remarks>
/// 【两类目标】查询脚本里自己写的类型/方法/局部函数有源码，跳过去即可；引用的 BCL 与
/// 第三方程序集只有元数据，只能生成声明。dnSpy 对两者都给出反编译文本，
/// 而这里对前者直接复用编辑器已有的跳转能力，避免"同一份代码两个地方显示、还不一样"。
/// <para>
/// 【为什么映射坐标要校验文本】用户代码是原样嵌进 <c>#line</c> 区间的，绝大多数情况下
/// "生成偏移 - CodeStart" 就是文档偏移。但方法声明会被 <c>WithoutTrivia</c> 重写（自动生成
/// 入口函数的那条路径），那时固定偏移会偏掉几十个字符。校验一次文本，对不上就退回收行号定位。
/// </para>
/// </remarks>
internal static partial class DefinitionResolver
{
    private const string MappedPath = "query.linq";

    public static DefinitionResult Resolve(
        SemanticModel model,
        SyntaxTree tree,
        int position,
        string code,
        int codeStart,
        CancellationToken cancellationToken)
    {
        if (code.Length == 0)
        {
            return DefinitionResult.None;
        }

        var root = tree.GetRoot(cancellationToken);
        var token = root.FindToken(Math.Clamp(position, 0, root.FullSpan.End));
        if (token.Parent is null)
        {
            return DefinitionResult.None;
        }

        var symbol = SymbolAt(model, token.Parent, cancellationToken);
        if (symbol is null)
        {
            return DefinitionResult.None;
        }

        // 扩展方法在调用点被"reduced"成一个少了 this 参数的版本，跳过去应该落在原始定义上。
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced })
        {
            symbol = reduced;
        }

        if (symbol is IAliasSymbol { Target: { } target })
        {
            symbol = target;
        }

        // 命名空间没有"定义"可看：跳到 using 列表里没什么意义，弹一份骨架也没有信息量。
        if (symbol is INamespaceSymbol)
        {
            return DefinitionResult.None;
        }

        if (TryMapToSource(tree, code, codeStart, symbol, cancellationToken, out var range))
        {
            return new DefinitionResult(
                DefinitionKind.Source,
                UserTitle(symbol),
                Range: range,
                Documentation: SymbolText.ExtractSummary(symbol));
        }

        return Describe(symbol);
    }

    /// <summary>
    /// 把一个已知符号写成"声明视图"（标题 + 骨架 + 文档 + 可点击成员）。
    /// </summary>
    /// <remarks>
    /// 【为什么单独抽出来】"转到定义"和"声明窗口里点成员行"最终要做的是同一件事：
    /// 手上有一个 <c>ISymbol</c>，把它变成用户能读的那一屏。两处各写一份必然走偏
    /// （一边加了锚点、另一边没有，表现就是"有的行能点、有的不能"）。
    /// <para>
    /// 注意这里**不做源码映射**：点成员行是从元数据骨架里往外跳，目标仍在元数据里；
    /// 万一目标是当前查询里的符号（理论上不会出现在元数据骨架里），给一份骨架也比什么都不给强。
    /// </para>
    /// </remarks>
    public static DefinitionResult Describe(ISymbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        if (symbol is IAliasSymbol { Target: { } target })
        {
            symbol = target;
        }

        var (declaration, trimmed, anchors) = MetadataDeclarationWriter.Write(symbol);
        return new DefinitionResult(
            DefinitionKind.Metadata,
            MetadataDeclarationWriter.TitleOf(symbol),
            declaration,
            AssemblyName: symbol.ContainingAssembly?.Name,
            Documentation: SymbolText.ExtractSummary(symbol),
            IsTrimmed: trimmed)
        {
            Anchors = anchors,
        };
    }

    /// <summary>
    /// 源码符号的标题：包装器造出来的容器名不能出现在用户眼前。
    /// </summary>
    /// <remarks>
    /// 用户写的是 <c>int Add(...)</c>，标题却是 <c>LpGenerated.QueryRunner.Add</c>——
    /// 那是宿主自己的实现细节，写进标题只会让人怀疑"这到底跳的是哪份代码"。
    /// 只剥掉生成容器这一层；用户自己写的命名空间/外层类型照常保留。
    /// </remarks>
    private static string UserTitle(ISymbol symbol) =>
        symbol.ContainingType is { } type && IsWrapperType(type)
            ? symbol.Name
            : MetadataDeclarationWriter.TitleOf(symbol);

    private static bool IsWrapperType(INamedTypeSymbol type) =>
        (string.Equals(type.Name, WrapperGenerator.GeneratedType, StringComparison.Ordinal) &&
         string.Equals(
             type.ContainingNamespace?.ToDisplayString(),
             WrapperGenerator.GeneratedNamespace,
             StringComparison.Ordinal))
        || (string.Equals(type.Name, ScriptQueryGenerator.ScriptClassName, StringComparison.Ordinal) &&
            type.ContainingNamespace?.IsGlobalNamespace == true);
}
