using System.Collections.Immutable;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

internal static partial class SymbolCompletionBuilder
{
    // 候选模型与排序：整条流水线的中间载体，Build 用、滤镜也用。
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
