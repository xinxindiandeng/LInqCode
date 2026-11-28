using System.Collections.Immutable;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

/// <summary>
/// 把 Roslyn 符号翻译成补全项：按上下文筛选、模糊匹配排序、同名方法合并成一条"n 个重载"。
/// </summary>
/// <remarks>
/// 【关键取舍】同名重载合并成一条，而不是像 <c>LookupSymbols</c> 原样铺开。
/// 参考程序（dnSpy）与主流 IDE 都是这个行为：用户先按名字选，再按参数挑。
/// 展开成 10 条 <c>WriteLine</c> 只会把列表撑爆，且每条前缀完全相同，排序毫无意义。
/// </remarks>
internal static class SymbolCompletionBuilder
{
    private const int MaxCompletions = 200;

    private static readonly string[] ExpressionKeywords =
    {
        "var", "new", "return", "await", "if", "else", "foreach", "for", "while", "do", "switch", "case",
        "try", "catch", "finally", "throw", "using", "lock", "class", "record", "struct", "interface", "enum",
        "delegate", "public", "private", "protected", "internal", "static", "readonly", "const", "async", "yield",
        "nameof", "typeof", "sizeof", "default", "null", "true", "false", "this", "base", "out", "ref", "in",
        "is", "as", "when", "where", "select", "from", "let", "orderby", "group", "by", "join", "on", "equals",
        "into", "ascending", "descending", "params", "virtual", "override", "abstract", "sealed", "partial",
        "dynamic", "with", "init", "required", "break", "continue", "goto", "checked", "unchecked", "unsafe",
    };

    private static readonly string[] TypeKeywords =
    {
        "void", "bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double",
        "decimal", "char", "string", "object", "dynamic", "var", "nint", "nuint",
    };

    private static readonly string[] DirectiveKeywords =
    {
        "if", "else", "elif", "endif", "region", "endregion", "define", "undef", "error", "warning",
        "line", "pragma", "nullable", "load",
    };

    public static IReadOnlyList<CompletionItem> Build(
        SemanticModel model,
        int position,
        CompletionContext context,
        int caret,
        CompletionMode mode,
        CancellationToken cancellationToken)
    {
        var target = context.Target;
        var prefix = context.Prefix;
        var replacementLength = Math.Max(0, caret - context.PrefixStart);

        var container = ResolveContainer(model, context, cancellationToken);
        if (target == CompletionTarget.Member && container is null)
        {
            // `UnknownType.` 这种：容器类型拿不到，宁可不弹，也不要退回成"全量符号"误导用户。
            return Array.Empty<CompletionItem>();
        }

        var candidates = new List<Candidate>(64);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // 指令行里只有预处理关键字，列一堆类型没有意义（也解释不了 `#i` 后面为什么会出现 ITimer）。
        var symbols = target == CompletionTarget.Directive
            ? ImmutableArray<ISymbol>.Empty
            : model.LookupSymbols(position, container, name: null, includeReducedExtensionMethods: true);

        foreach (var symbol in symbols)
        {
            if (!IsCompletable(symbol) || !Accepts(symbol, target))
            {
                continue;
            }

            var name = DisplayNameOf(symbol, target);
            if (!CompletionMatcher.TryMatch(name, prefix, out var rank, out _))
            {
                continue;
            }

            if (symbol is IMethodSymbol method)
            {
                // 重载合并：同名同元数只留一条，参数最少的那条最能代表"怎么调用"。
                var key = $"M|{name}|{method.Arity}";
                var existing = candidates.FindIndex(item => item.Key == key);
                if (existing >= 0)
                {
                    candidates[existing] = candidates[existing].WithOverload(method);
                    continue;
                }

                candidates.Add(Candidate.ForMethod(name, method, rank, container));
                continue;
            }

            var detail = SymbolText.Signature(symbol);
            if (!seen.Add($"{SymbolText.KindName(symbol)}|{name}|{detail}"))
            {
                continue;
            }

            candidates.Add(new Candidate(
                Key: $"S|{detail}",
                DisplayText: name,
                InsertText: name,
                Kind: SymbolText.KindName(symbol),
                Detail: detail,
                Documentation: SymbolText.ExtractSummary(symbol),
                SortText: IsInherited(symbol, container) ? "7" : SymbolText.SortKey(symbol),
                Rank: rank,
                TypeHint: SymbolText.TypeHint(symbol),
                ValueTypes: TypesOf(symbol)));
        }

        foreach (var keyword in KeywordsFor(target))
        {
            if (!CompletionMatcher.TryMatch(keyword, prefix, out var rank, out _))
            {
                continue;
            }

            candidates.Add(new Candidate(
                Key: "K|" + keyword,
                DisplayText: keyword,
                InsertText: keyword,
                Kind: "Keyword",
                Detail: null,
                Documentation: null,
                SortText: "0",
                Rank: rank,
                TypeHint: null,
                Source: "Keyword"));
        }

        if (target == CompletionTarget.Expression)
        {
            foreach (var snippet in CompletionSnippets.Match(prefix))
            {
                // 与关键字/符号同名时不重复列出：列表里出现两条 "for" 只会让人犹豫。
                if (candidates.Any(item => string.Equals(
                        item.DisplayText, snippet.Shortcut, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                candidates.Add(new Candidate(
                    Key: "N|" + snippet.Shortcut,
                    DisplayText: snippet.Shortcut,
                    InsertText: snippet.Template,
                    Kind: "Snippet",
                    Detail: snippet.Description,
                    Documentation: null,
                    SortText: "9",
                    Rank: CompletionMatcher.RankExact,
                    TypeHint: null,
                    Source: "Snippet",
                    CaretOffset: snippet.CaretOffset));
            }
        }

        if (mode == CompletionMode.Context)
        {
            BoostMatchingTypes(model, candidates, position, cancellationToken);
        }

        candidates.Sort(static (left, right) => left.CompareTo(right));

        var items = new List<CompletionItem>(Math.Min(candidates.Count, MaxCompletions));
        foreach (var candidate in candidates)
        {
            if (items.Count >= MaxCompletions)
            {
                break;
            }

            items.Add(new CompletionItem(
                candidate.DisplayText,
                candidate.InsertText,
                candidate.Kind,
                candidate.Detail,
                candidate.Documentation,
                context.PrefixStart,
                replacementLength,
                candidate.SortText)
            {
                OverloadCount = candidate.OverloadCount,
                TypeHint = candidate.TypeHint,
                CaretOffset = candidate.CaretOffset,
                Source = candidate.Source,
                Rank = candidate.Rank,
            });
        }

        return items;
    }

    /// <summary>成员访问看左侧表达式/限定名的类型；其余位置没有容器。</summary>
    private static INamespaceOrTypeSymbol? ResolveContainer(
        SemanticModel model,
        CompletionContext context,
        CancellationToken cancellationToken)
    {
        if (context.Owner is not { } owner)
        {
            return null;
        }

        if (owner.Expression is { } expression)
        {
            // 源码残缺时 GetTypeInfo 依然可用：Roslyn 的错误容忍绑定能救回 lambda 形参、查询变量、
            // 匿名投影、foreach/模式变量等场景（见 TypeInferenceCompletionTests），因此不自建推断。
            var typeInfo = model.GetTypeInfo(expression, cancellationToken);
            var type = typeInfo.Type ?? typeInfo.ConvertedType;
            if (type is { TypeKind: not TypeKind.Error } and { SpecialType: not SpecialType.System_Void })
            {
                return type;
            }

            // `System.Cons` 这种限定名会被解析成成员访问，`System` 作为表达式没有类型，
            // 但它的符号是命名空间——退回符号信息才能列出命名空间成员。
            return model.GetSymbolInfo(expression, cancellationToken).Symbol as INamespaceOrTypeSymbol;
        }

        if (owner.Name is { } name)
        {
            var symbol = model.GetSymbolInfo(name, cancellationToken).Symbol;
            return symbol as INamespaceOrTypeSymbol;
        }

        return null;
    }

    /// <summary>
    /// Ctrl+Space 的上下文补全：把"值能直接当目标类型用"的候选提到最前。
    /// </summary>
    /// <remarks>
    /// 【只排序，不过滤】用户可能正想写一个需要转换的表达式（<c>long total = count * 2</c> 里 count 是 int），
    /// 把不兼容的藏起来会让"明明存在的名字"凭空消失，那是最难排查的一类体验问题。
    /// <para>
    /// 【关键取舍】重载按"集合里有没有一条兼容"判断，而不是拿代表签名的那条定生死。
    /// <c>list.Concat</c> 既可能返回 <c>IEnumerable&lt;T&gt;</c> 也可能返回别的——合并成一条后若只留最后合并进来的返回类型，
    /// 换个重载顺序结论就翻转。这里收集全部返回类型：任一兼容就算兼容（展开后用户能看到那条），
    /// 全都不兼容才降权。这才是"对返回类型不兼容的重载降权"，而不是"整条同名候选降权"。
    /// </para>
    /// 三档：<c>0</c> 兼容（提到最前）、<c>1</c> 其余（保持默认位置）。
    /// <para>
    /// 【为什么不下沉】试过给不兼容项 <c>Boost = 2</c> 让它们沉到最后，结果
    /// <c>int count = |</c> 这种位置的候选超过 <see cref="MaxCompletions"/> 上限，
    /// 被下沉的局部变量直接掉出列表——用户发现"明明存在的名字不见了"。
    /// 那已经是过滤而不是排序；所以只做"往上提"，不做"往下压"。
    /// </para>
    /// </remarks>
    private static void BoostMatchingTypes(
        SemanticModel model,
        List<Candidate> candidates,
        int position,
        CancellationToken cancellationToken)
    {
        if (ExpectedTypeAnalyzer.Expected(model, position, cancellationToken) is not { } expected)
        {
            return;
        }

        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            if (candidate.ValueTypes.IsDefaultOrEmpty)
            {
                continue;
            }

            foreach (var valueType in candidate.ValueTypes)
            {
                if (model.Compilation.ClassifyCommonConversion(valueType, expected).IsImplicit)
                {
                    // CompareTo 先比 Boost，因此这里与名字命中的 Rank 互不干扰。
                    candidates[index] = candidate with { Boost = 0 };
                    break;
                }
            }
        }
    }

    /// <summary>候选"填进去以后的值"是什么类型；类型名、命名空间、void 方法没有值类型。</summary>
    /// <remarks>
    /// 泛型方法返回 null：返回类型里含它自己的类型参数（<c>Select</c> 返回 <c>IEnumerable&lt;TResult&gt;</c>），
    /// 与目标类型做转换判定会得到不可信的结论，宁可按"未知"处理，保持默认位置。
    /// </remarks>
    private static ITypeSymbol? ValueTypeOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { ReturnsVoid: true } => null,
        IMethodSymbol { IsGenericMethod: true } => null,
        IMethodSymbol method => Usable(method.ReturnType),
        IPropertySymbol property => Usable(property.Type),
        IFieldSymbol field => Usable(field.Type),
        IEventSymbol @event => Usable(@event.Type),
        ILocalSymbol local => Usable(local.Type),
        IParameterSymbol parameter => Usable(parameter.Type),
        _ => null,
    };

    /// <summary>错误类型参与转换判定会得到"看似兼容"的假阳性，直接当未知。</summary>
    private static ITypeSymbol? Usable(ITypeSymbol type) =>
        type.TypeKind is TypeKind.Error or TypeKind.Dynamic ? null : type;

    private static ImmutableArray<ITypeSymbol> TypesOf(ISymbol symbol) =>
        ValueTypeOf(symbol) is { } type
            ? ImmutableArray.Create(type)
            : ImmutableArray<ITypeSymbol>.Empty;

    private static bool Accepts(ISymbol symbol, CompletionTarget target) => target switch
    {
        // 类型位置允许命名空间（new System.Collections.Generic.List<int>() 这种全限定写法）。
        CompletionTarget.Type => symbol is INamedTypeSymbol or ITypeParameterSymbol or INamespaceSymbol,
        CompletionTarget.Namespace => symbol is INamespaceSymbol or INamedTypeSymbol,
        CompletionTarget.Attribute => symbol is INamedTypeSymbol type && IsAttribute(type),
        // 成员位置里混进命名空间没有意义（`x.System` 不合法），但 Roslyn 一般不会返回，这里不额外过滤。
        _ => true,
    };

    private static bool IsAttribute(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == "System.Attribute")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>特性位置省掉 <c>Attribute</c> 后缀，与手写 <c>[Obsolete]</c> 的写法一致。</summary>
    private static string DisplayNameOf(ISymbol symbol, CompletionTarget target)
    {
        const string suffix = "Attribute";
        return target == CompletionTarget.Attribute &&
               symbol.Name.Length > suffix.Length &&
               symbol.Name.EndsWith(suffix, StringComparison.Ordinal)
            ? symbol.Name[..^suffix.Length]
            : symbol.Name;
    }

    private static bool IsInherited(ISymbol symbol, ISymbol? container) =>
        symbol.ContainingType is not null &&
        container is not null &&
        !SymbolEqualityComparer.Default.Equals(symbol.ContainingType, container);

    private static bool IsCompletable(ISymbol symbol)
    {
        if (!symbol.CanBeReferencedByName || string.IsNullOrEmpty(symbol.Name))
        {
            return false;
        }

        if (symbol.Name.StartsWith('<') || symbol.Name.StartsWith('.'))
        {
            return false;
        }

        if (symbol is IMethodSymbol { MethodKind: not (MethodKind.Ordinary or MethodKind.ReducedExtension or MethodKind.LocalFunction) })
        {
            return false;
        }

        if (symbol is ITypeSymbol { TypeKind: TypeKind.Error or TypeKind.Array or TypeKind.Pointer or TypeKind.FunctionPointer })
        {
            return false;
        }

        // [EditorBrowsable(Never)] 与 [Obsolete(error: true)] 对用户没有意义；
        // 但当前脚本自己声明的符号即使打了标记也要给出来，否则用户看不到自己刚写的东西。
        if (!IsDeclaredInSource(symbol) && HasEditorBrowsableNever(symbol))
        {
            return false;
        }

        return !HasObsoleteError(symbol);
    }

    private static bool IsDeclaredInSource(ISymbol symbol) =>
        symbol.Locations.Any(location => location.IsInSource);

    private static bool HasEditorBrowsableNever(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
        attribute.AttributeClass?.ToDisplayString() == "System.ComponentModel.EditorBrowsableAttribute" &&
        attribute.ConstructorArguments.Length == 1 &&
        attribute.ConstructorArguments[0].Value is 1);

    private static bool HasObsoleteError(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
        attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute" &&
        attribute.ConstructorArguments.Length >= 2 &&
        attribute.ConstructorArguments[1].Value is true);

    private static IEnumerable<string> KeywordsFor(CompletionTarget target) => target switch
    {
        CompletionTarget.Expression => ExpressionKeywords,
        CompletionTarget.Type => TypeKeywords,
        CompletionTarget.Directive => DirectiveKeywords,
        _ => Array.Empty<string>(),
    };

    /// <summary>补全项的可变原型：先收集、合并、排序，最后才投影成不可变的 <see cref="CompletionItem"/>。</summary>
    private sealed record Candidate(
        string Key,
        string DisplayText,
        string InsertText,
        string Kind,
        string? Detail,
        string? Documentation,
        string SortText,
        int Rank,
        string? TypeHint,
        string Source = "Symbol",
        int OverloadCount = 1,
        int CaretOffset = -1,
        int ParameterCount = int.MaxValue,
        ImmutableArray<ITypeSymbol> ValueTypes = default,
        int Boost = 1)
    {
        public static Candidate ForMethod(string name, IMethodSymbol method, int rank, ISymbol? container)
        {
            var detail = SymbolText.Signature(method);
            var documentation = SymbolText.ExtractSummary(method);
            var sortText = IsInherited(method, container) ? "7" : SymbolText.SortKey(method);

            // 泛型方法不自动补括号：`Foo()` 对 `Foo<T>()` 是错的，补上去反而要用户删。
            var insert = method.IsGenericMethod ? name : name + "()";
            var caretOffset = method.IsGenericMethod ? insert.Length : name.Length + 1;

            return new Candidate(
                Key: $"M|{name}|{method.Arity}",
                DisplayText: name,
                InsertText: insert,
                Kind: SymbolText.KindName(method),
                Detail: detail,
                Documentation: documentation,
                SortText: sortText,
                Rank: rank,
                TypeHint: SymbolText.TypeHint(method),
                CaretOffset: caretOffset,
                ParameterCount: method.Parameters.Length,
                ValueTypes: TypesOf(method));
        }

        public Candidate WithOverload(IMethodSymbol method)
        {
            var count = OverloadCount + 1;

            // 返回类型是"集合"，不是"最后一个重载的返回类型"：合并顺序不该决定上下文补全的排序结果。
            var types = ValueTypes.IsDefault ? ImmutableArray<ITypeSymbol>.Empty : ValueTypes;
            if (ValueTypeOf(method) is { } type && !types.Contains(type, SymbolEqualityComparer.Default))
            {
                types = types.Add(type);
            }

            if (method.Parameters.Length >= ParameterCount)
            {
                return this with { OverloadCount = count, ValueTypes = types };
            }

            // 参数更少的重载更适合当"代表签名"：提示更短，也更容易调用。
            var insert = method.IsGenericMethod ? method.Name : method.Name + "()";
            return this with
            {
                OverloadCount = count,
                Detail = SymbolText.Signature(method),
                Documentation = Documentation ?? SymbolText.ExtractSummary(method),
                TypeHint = SymbolText.TypeHint(method),
                InsertText = insert,
                CaretOffset = method.IsGenericMethod ? insert.Length : method.Name.Length + 1,
                ParameterCount = method.Parameters.Length,
                ValueTypes = types,
            };
        }

        public int CompareTo(Candidate other)
        {
            if (Boost != other.Boost)
            {
                return Boost.CompareTo(other.Boost);
            }

            var bySort = string.CompareOrdinal(SortText, other.SortText);
            if (bySort != 0)
            {
                return bySort;
            }

            if (Rank != other.Rank)
            {
                return Rank.CompareTo(other.Rank);
            }

            if (DisplayText.Length != other.DisplayText.Length)
            {
                return DisplayText.Length.CompareTo(other.DisplayText.Length);
            }

            var byName = string.Compare(DisplayText, other.DisplayText, StringComparison.OrdinalIgnoreCase);
            return byName != 0
                ? byName
                : string.CompareOrdinal(Detail, other.Detail);
        }
    }
}
