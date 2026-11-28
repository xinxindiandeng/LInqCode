using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

/// <summary>
/// 推断"光标处应该填什么类型"——目标类型 / 期望类型，供 Ctrl+Space 的上下文补全重排候选。
/// </summary>
/// <remarks>
/// 【为什么要它】<c>int count = |</c> 与 <c>var count = |</c> 的候选不该一样：
/// 前者用户已经表态"我要一个 int"，能直接给出 int 的那几个候选就该排最前。
/// <para>
/// 【只排序，不过滤】把不兼容的候选藏起来风险太大——用户常常正想写一个需要转换的表达式
/// （<c>long total = count * 2</c> 里 <c>count</c> 是 int）。排到前面已经能省掉大部分翻找，
/// 藏起来则可能让"明明存在的名字"消失，那是最难排查的一类体验问题。
/// </para>
/// 【关键取舍】判定用"光标位置落在哪个区间"，不用"光标节点是不是某个子节点"。
/// 补全时代码本来就缺一块（<c>int count = </c> 后面什么都没有），缺表达式时子节点是 Missing 节点，
/// 身份比较会全部落空；位置区间判断对残缺结构天然免疫。
/// </remarks>
internal static class ExpectedTypeAnalyzer
{
    /// <summary>取 <paramref name="position"/> 处的期望类型；判断不出时返回 null。</summary>
    public static ITypeSymbol? Expected(SemanticModel model, int position, CancellationToken cancellationToken)
    {
        if (position <= 0)
        {
            return null;
        }

        var root = model.SyntaxTree.GetRoot(cancellationToken);
        var node = root.FindToken(position - 1).Parent;
        if (node is null)
        {
            return null;
        }

        for (var ancestor = node; ancestor is not null; ancestor = ancestor.Parent)
        {
            switch (ancestor)
            {
                case EqualsValueClauseSyntax equals when After(equals.EqualsToken, position):
                    return DeclarationType(model, equals, cancellationToken);

                case AssignmentExpressionSyntax assignment when After(assignment.OperatorToken, position):
                    return Usable(model.GetTypeInfo(assignment.Left, cancellationToken).Type);

                case ReturnStatementSyntax statement when After(statement.ReturnKeyword, position):
                    return ReturnTypeOf(model, statement.SpanStart);

                case ArrowExpressionClauseSyntax arrow when After(arrow.ArrowToken, position):
                    return ReturnTypeOf(model, arrow.SpanStart);

                case CastExpressionSyntax cast when After(cast.OpenParenToken, position):
                    return Usable(model.GetTypeInfo(cast.Type, cancellationToken).Type);

                case ArgumentListSyntax list:
                    return ArgumentType(model, list, position, cancellationToken);

                // 越过语句/成员边界就不再猜：再往外一层已经是"另一个表达式"的上下文了。
                case StatementSyntax or MemberDeclarationSyntax:
                    return null;
            }
        }

        return null;
    }

    /// <summary>光标是否在某个记号之后（用它判断"已经进入了这个槽位的值区域"）。</summary>
    private static bool After(SyntaxToken token, int position) =>
        token.SpanStart + token.Span.Length <= position;

    /// <summary><c>int x = |</c> / <c>string Name { get; } = |</c> 的声明类型；<c>var</c> 没有期望类型。</summary>
    private static ITypeSymbol? DeclarationType(
        SemanticModel model,
        EqualsValueClauseSyntax equals,
        CancellationToken cancellationToken) => equals.Parent switch
    {
        VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } when !declaration.Type.IsVar =>
            Usable(model.GetTypeInfo(declaration.Type, cancellationToken).Type),
        PropertyDeclarationSyntax property => Usable(model.GetTypeInfo(property.Type, cancellationToken).Type),
        _ => null,
    };

    /// <summary>实参位置：按光标前的逗号数算下标，再取被调方法的形参类型；重载没定下来时挨个候选试。</summary>
    private static ITypeSymbol? ArgumentType(
        SemanticModel model,
        ArgumentListSyntax list,
        int position,
        CancellationToken cancellationToken)
    {
        if (list.Parent is not InvocationExpressionSyntax invocation)
        {
            return null;
        }

        var index = ArgumentPositions.IndexAt(list, position);
        if (index < 0)
        {
            return null;
        }

        var name = ArgumentPositions.NameAt(list, position);
        var info = model.GetSymbolInfo(invocation, cancellationToken);

        return info.Symbol is IMethodSymbol resolved
            ? ParameterType(resolved, index, name)
            : FirstParameterType(info.CandidateSymbols.OfType<IMethodSymbol>(), index, name);
    }

    private static ITypeSymbol? FirstParameterType(
        IEnumerable<IMethodSymbol> methods,
        int index,
        string? name)
    {
        foreach (var method in methods)
        {
            if (ParameterType(method, index, name) is { } type)
            {
                return type;
            }
        }

        return null;
    }

    private static ITypeSymbol? ParameterType(IMethodSymbol method, int index, string? name)
    {
        // 归约后的扩展方法已经把 this 参数摘掉，形参下标与实参下标一一对应，不用再补偏移。
        if (name is not null)
        {
            foreach (var parameter in method.Parameters)
            {
                if (string.Equals(parameter.Name, name, StringComparison.Ordinal))
                {
                    return Usable(parameter.Type);
                }
            }

            return null;
        }

        return index >= 0 && index < method.Parameters.Length
            ? Usable(method.Parameters[index].Type)
            : null;
    }

    /// <summary><c>return |</c> 与表达式体成员：取所在方法的返回类型。</summary>
    private static ITypeSymbol? ReturnTypeOf(SemanticModel model, int position)
    {
        if (model.GetEnclosingSymbol(position) is not IMethodSymbol method)
        {
            return null;
        }

        // 泛型方法的返回类型里有自己的类型参数，换算不可判，直接放弃重排。
        return method.IsGenericMethod ? null : Usable(method.ReturnType);
    }

    /// <summary>错误类型、void、dynamic 都不参与"是否匹配"的判断。</summary>
    private static ITypeSymbol? Usable(ITypeSymbol? type) => type switch
    {
        null => null,
        { TypeKind: TypeKind.Error or TypeKind.Dynamic } => null,
        { SpecialType: SpecialType.System_Void } => null,
        ITypeParameterSymbol => null,
        _ => type,
    };
}
