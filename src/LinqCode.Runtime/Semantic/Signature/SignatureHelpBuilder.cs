using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic.Signature;

/// <summary>
/// 光标落在实参列表里时，算出"当前该填第几个形参、它是什么类型"——方法调用参数提示。
/// </summary>
/// <remarks>
/// 【为什么要它】<c>list.Where(|</c> 摆着一长串重载，靠记忆分辨 <c>Func&lt;T,bool&gt;</c> 与
/// <c>Func&lt;T,int,bool&gt;</c> 不现实。参数提示把"当前这一位要什么"直接摆出来。
/// <para>
/// 【和补全的分工】补全回答"这里能写哪些名字"，参数提示回答"这里要什么类型"。
/// 前者给列表，后者给签名——两者在同一次输入里会同时有用，所以刻意不做成同一只弹窗。
/// </para>
/// 【关键取舍】语法残缺（<c>Foo(a, |</c>）时结构里没有"第二个实参"节点，因此位置判定一律用
/// "逗号计数"，不依赖节点身份；候选符号取 <c>Symbol</c> 优先、<c>CandidateSymbols</c> 兜底。
/// </remarks>
internal static class SignatureHelpBuilder
{
    /// <summary>最多列这么多条重载：再多浮层就挡住代码了，用户需要的是"当前这条"。</summary>
    private const int MaxSignatures = 6;

    public static SignatureHelp Build(
        SemanticModel model,
        int position,
        int codeStart,
        CancellationToken cancellationToken)
    {
        if (position <= 0)
        {
            return SignatureHelp.Empty;
        }

        var root = model.SyntaxTree.GetRoot(cancellationToken);
        if (FindArgumentList(root.FindToken(position - 1), position) is not { } list)
        {
            return SignatureHelp.Empty;
        }

        var sources = Resolve(model, list, cancellationToken);
        if (sources.Count == 0)
        {
            return SignatureHelp.Empty;
        }

        var index = ArgumentPositions.IndexAt(list, position);
        var name = ArgumentPositions.NameAt(list, position);

        var signatures = new List<SignatureHint>(Math.Min(sources.Count, MaxSignatures));
        foreach (var source in sources.Take(MaxSignatures))
        {
            signatures.Add(Create(source, source.ParameterIndex(index, name)));
        }

        return new SignatureHelp(signatures, 0, ToDocumentRange(ArgumentPositions.SpanAt(list, position), codeStart));
    }

    /// <summary>
    /// 生成代码坐标 → 用户文档坐标。
    /// </summary>
    /// <remarks>
    /// 用户代码是原样嵌入 <c>#line</c> 区间的（<see cref="Compilation.WrapperGenerator"/> 不加缩进），
    /// 所以两者只差一个固定偏移。这里做一次 clamp，宁可高亮少一截，也不要把越界的偏移抛给编辑器。
    /// </remarks>
    private static SourceRange ToDocumentRange(TextSpan span, int codeStart)
    {
        if (span.Length == 0)
        {
            return SourceRange.Empty;
        }

        var start = span.Start - codeStart;
        return start < 0 ? SourceRange.Empty : new SourceRange(start, span.Length);
    }

    /// <summary>从光标处向上找实参列表，并要求光标确实落在括号之间。</summary>
    private static BaseArgumentListSyntax? FindArgumentList(SyntaxToken token, int position)
    {
        for (var node = token.Parent; node is not null; node = node.Parent)
        {
            if (node is BaseArgumentListSyntax list)
            {
                // 基类不暴露括号记号（圆括号与方括号名字不同），这里按具体类型取。
                var (openEnd, closeStart, closeMissing) = list switch
                {
                    ArgumentListSyntax paren => (paren.OpenParenToken.Span.End, paren.CloseParenToken.SpanStart, paren.CloseParenToken.IsMissing),
                    BracketedArgumentListSyntax bracket => (bracket.OpenBracketToken.Span.End, bracket.CloseBracketToken.SpanStart, bracket.CloseBracketToken.IsMissing),
                    _ => (-1, -1, true),
                };

                // 括号还没打（`Foo|`）或已经出了右括号（`)` 之后）都不该提示。
                if (position < openEnd)
                {
                    return null;
                }

                return closeMissing || position <= closeStart ? list : null;
            }

            // 越过语句/成员边界就说明根本不在调用里，不必再往上爬。
            if (node is StatementSyntax or MemberDeclarationSyntax)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>把列表的宿主节点翻译成候选签名；已解析的那条排最前。</summary>
    private static List<SignatureSource> Resolve(
        SemanticModel model,
        BaseArgumentListSyntax list,
        CancellationToken cancellationToken)
    {
        var sources = new List<SignatureSource>(4);
        var info = list.Parent switch
        {
            InvocationExpressionSyntax invocation => model.GetSymbolInfo(invocation, cancellationToken),
            ObjectCreationExpressionSyntax creation => model.GetSymbolInfo(creation, cancellationToken),
            ImplicitObjectCreationExpressionSyntax implicitCreation => model.GetSymbolInfo(implicitCreation, cancellationToken),
            ConstructorInitializerSyntax initializer => model.GetSymbolInfo(initializer, cancellationToken),
            ElementAccessExpressionSyntax elementAccess => model.GetSymbolInfo(elementAccess, cancellationToken),
            _ => default(SymbolInfo),
        };

        // 索引器不是方法，签名写法也不同（this[...]），单独一条路径。
        if (list.Parent is ElementAccessExpressionSyntax)
        {
            if (info.Symbol is IPropertySymbol { IsIndexer: true } indexer)
            {
                sources.Add(SignatureSource.ForIndexer(indexer));
            }

            foreach (var candidate in info.CandidateSymbols.OfType<IPropertySymbol>())
            {
                if (candidate.IsIndexer && !sources.Any(source => source.Matches(candidate.Parameters)))
                {
                    sources.Add(SignatureSource.ForIndexer(candidate));
                }
            }

            return sources;
        }

        AddMethod(sources, info.Symbol as IMethodSymbol);
        foreach (var candidate in info.CandidateSymbols.OfType<IMethodSymbol>())
        {
            AddMethod(sources, candidate);
        }

        return sources;
    }

    /// <summary>同一个方法可能既是 <c>Symbol</c> 又出现在候选里，按签名去重。</summary>
    private static void AddMethod(List<SignatureSource> sources, IMethodSymbol? method)
    {
        if (method is null ||
            method.MethodKind is not (MethodKind.Ordinary or MethodKind.Constructor or MethodKind.ReducedExtension or MethodKind.LocalFunction))
        {
            return;
        }

        var signature = SignatureSource.SignatureOf(method);
        if (sources.Any(source => string.Equals(source.Signature, signature, StringComparison.Ordinal)))
        {
            return;
        }

        sources.Add(SignatureSource.ForMethod(method, signature));
    }

    private static SignatureHint Create(SignatureSource source, int activeParameter)
    {
        var parameters = new List<ParameterHint>(source.Parameters.Length);
        foreach (var parameter in source.Parameters)
        {
            parameters.Add(new ParameterHint(
                SymbolText.ParameterLabel(parameter),
                SymbolText.ShortType(parameter.Type),
                parameter.Name,
                source.ParameterDocs.TryGetValue(parameter.Name, out var doc) ? doc : null,
                parameter.IsOptional,
                parameter.IsParams));
        }

        var active = parameters.Count == 0 ? -1 : Math.Clamp(activeParameter, 0, parameters.Count - 1);
        return new SignatureHint(source.Signature, source.Documentation, parameters, active);
    }

    /// <summary>一条候选签名的原料：展示文本 + 形参 + 文档。</summary>
    private sealed record SignatureSource(
        string Signature,
        ImmutableArray<IParameterSymbol> Parameters,
        string? Documentation,
        IReadOnlyDictionary<string, string> ParameterDocs)
    {
        public static string SignatureOf(IMethodSymbol method)
        {
            var name = method.MethodKind == MethodKind.Constructor
                ? $"new {SymbolText.ShortType(method.ContainingType)}"
                : method.Name + TypeArguments(method);
            return $"{name}({string.Join(", ", method.Parameters.Select(SymbolText.ParameterLabel))})";
        }

        public static SignatureSource ForMethod(IMethodSymbol method, string signature) => new(
            signature,
            method.Parameters,
            SymbolText.ExtractSummary(method),
            SymbolText.ExtractParameterDocs(method));

        public static SignatureSource ForIndexer(IPropertySymbol indexer) => new(
            $"this[{string.Join(", ", indexer.Parameters.Select(SymbolText.ParameterLabel))}]",
            indexer.Parameters,
            SymbolText.ExtractSummary(indexer),
            SymbolText.ExtractParameterDocs(indexer));

        /// <summary>是否与给定形参列表是同一个签名（索引器候选去重用）。</summary>
        public bool Matches(ImmutableArray<IParameterSymbol> parameters) =>
            Parameters.Length == parameters.Length &&
            Parameters.Zip(parameters, (left, right) => SymbolEqualityComparer.Default.Equals(left.Type, right.Type))
                .All(same => same);

        /// <summary>
        /// 当前正在填第几个形参：具名实参按名字找，position 按下标；<c>params</c> 之后全部算最后一位。
        /// </summary>
        public int ParameterIndex(int index, string? name)
        {
            if (Parameters.Length == 0)
            {
                return -1;
            }

            if (name is not null)
            {
                for (var slot = 0; slot < Parameters.Length; slot++)
                {
                    if (string.Equals(Parameters[slot].Name, name, StringComparison.Ordinal))
                    {
                        return slot;
                    }
                }
            }

            return Parameters[^1].IsParams && index >= Parameters.Length
                ? Parameters.Length - 1
                : Math.Min(index, Parameters.Length - 1);
        }

        private static string TypeArguments(IMethodSymbol method) =>
            method.IsGenericMethod
                ? $"<{string.Join(", ", method.TypeParameters.Select(parameter => parameter.Name))}>"
                : string.Empty;
    }
}
