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
internal static class DefinitionResolver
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

    /// <summary>光标 token 对应的符号：先按引用查，再按声明查，最后退到类型信息。</summary>
    private static ISymbol? SymbolAt(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var info = model.GetSymbolInfo(node, cancellationToken);
        if (info.Symbol is { } resolved)
        {
            return resolved;
        }

        // 方法组（`list.Where` 还没写括号）只给候选不给 Symbol，取第一个才会有响应。
        if (info.CandidateSymbols.Length > 0)
        {
            return info.CandidateSymbols[0];
        }

        if (model.GetDeclaredSymbol(node, cancellationToken) is { } declared)
        {
            return declared;
        }

        // `int` 这种预定义类型关键字没有符号信息，但类型信息里有 System.Int32。
        var typeInfo = model.GetTypeInfo(node, cancellationToken);
        return typeInfo.Type ?? typeInfo.ConvertedType;
    }

    /// <summary>
    /// 声明里"名字"的位置，而不是整条声明。
    /// </summary>
    /// <remarks>
    /// 跳到 <c>int Add(int a, int b) =&gt; a + b;</c> 时把整行选中，看起来像"选了代码"而不是"定位到定义"；
    /// 只圈标识符才和 VS/dnSpy 一致，也不会在长声明上把视口滚到看不出重点的位置。
    /// </remarks>
    private static TextSpan NameSpan(SyntaxNode node) => node switch
    {
        LocalFunctionStatementSyntax function => function.Identifier.Span,
        MethodDeclarationSyntax method => method.Identifier.Span,
        BaseTypeDeclarationSyntax type => type.Identifier.Span,
        DelegateDeclarationSyntax declaration => declaration.Identifier.Span,
        PropertyDeclarationSyntax property => property.Identifier.Span,
        VariableDeclaratorSyntax variable => variable.Identifier.Span,
        ParameterSyntax parameter => parameter.Identifier.Span,
        _ => node.Span,
    };

    /// <summary>
    /// 把当前文档里的声明节点映射回用户代码区间（只取名字部分）；「转到成员」复用同一套坐标换算。
    /// </summary>
    internal static bool TryMapDeclaration(
        SyntaxTree tree,
        string code,
        int codeStart,
        SyntaxNode node,
        CancellationToken cancellationToken,
        out SourceRange range) =>
        TryMapSpan(tree, code, codeStart, NameSpan(node), cancellationToken, out range);

    /// <summary>符号声明在当前文档里时，算出它在用户代码中的区间。</summary>
    private static bool TryMapToSource(
        SyntaxTree tree,
        string code,
        int codeStart,
        ISymbol symbol,
        CancellationToken cancellationToken,
        out SourceRange range)
    {
        range = SourceRange.Empty;

        if (symbol.Locations.All(location => !location.IsInSource))
        {
            return false;
        }

        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            var node = reference.GetSyntax(cancellationToken);
            if (node.SyntaxTree != tree)
            {
                continue;
            }

            if (TryMapSpan(tree, code, codeStart, NameSpan(node), cancellationToken, out range))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryMapSpan(
        SyntaxTree tree,
        string code,
        int codeStart,
        TextSpan span,
        CancellationToken cancellationToken,
        out SourceRange range)
    {
        range = SourceRange.Empty;
        if (span.Length == 0)
        {
            return false;
        }

        // 首选：用户代码原样嵌入，固定偏移即可命中。校验文本是为了挡住"重写过声明"的分支。
        var start = span.Start - codeStart;
        if (start >= 0 && start + span.Length <= code.Length)
        {
            var generated = tree.GetText(cancellationToken).ToString(span);
            if (string.CompareOrdinal(code, start, generated, 0, span.Length) == 0)
            {
                range = new SourceRange(start, span.Length);
                return true;
            }
        }

        // 兜底一：按 #line 映射出来的行号定位（列号在生成代码里可能因重排而偏，夹到行尾）。
        var location = tree.GetLocation(span);
        var mapped = location.GetMappedLineSpan();
        if (mapped.HasMappedPath && string.Equals(mapped.Path, MappedPath, StringComparison.Ordinal))
        {
            var offset = OffsetOf(code, mapped.StartLinePosition);
            if (offset >= 0)
            {
                range = new SourceRange(offset, Math.Min(span.Length, code.Length - offset));
                return range.Length > 0;
            }
        }

        // 兜底二：拿首行文本去搜。声明被 WithoutTrivia 重写时行内空白会变，但名字和类型还在。
        var firstLine = tree.GetText(cancellationToken).GetSubText(span).ToString();
        var newline = firstLine.IndexOfAny(['\r', '\n']);
        if (newline > 0)
        {
            firstLine = firstLine[..newline];
        }

        firstLine = firstLine.Trim();
        if (firstLine.Length == 0)
        {
            return false;
        }

        var found = code.IndexOf(firstLine, StringComparison.Ordinal);
        if (found < 0)
        {
            return false;
        }

        range = new SourceRange(found, Math.Min(firstLine.Length, code.Length - found));
        return true;
    }

    /// <summary>把"行号 + 列号"换算成字符串偏移；行号越界返回 -1。</summary>
    private static int OffsetOf(string code, LinePosition position)
    {
        var line = 0;
        var offset = 0;
        while (line < position.Line && offset < code.Length)
        {
            var newline = code.IndexOf('\n', offset);
            if (newline < 0)
            {
                return -1;
            }

            offset = newline + 1;
            line++;
        }

        if (line != position.Line)
        {
            return -1;
        }

        var end = code.IndexOf('\n', offset);
        if (end < 0)
        {
            end = code.Length;
        }

        // 列号可能指向行尾之后（生成代码里没有这段缩进），夹到行尾不会把位置指到下一行。
        var column = Math.Clamp(position.Character, 0, end - offset);
        return offset + column;
    }
}
