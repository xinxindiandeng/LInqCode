using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class MetadataDeclarationWriter
{
    // 命名空间/类型链：由符号反推外层链，供嵌套类型判定与全名拼装。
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
