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
internal static partial class SymbolCompletionBuilder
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
}
