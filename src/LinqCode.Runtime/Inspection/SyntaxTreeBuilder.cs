using System.Collections.Concurrent;
using System.Reflection;
using LinqCode.Abstractions.Inspection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Inspection;

/// <summary>把源码解析为带层级与 Span 的语法树行，供结果区 Syntax 表格渲染。</summary>
internal static class SyntaxTreeBuilder
{
    private const int MaxRows = 4000;
    private const int MaxTextLength = 72;

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> PropertyCache = new();

    public static SyntaxTreeSnapshot Build(string code)
    {
        var root = CSharpSyntaxTree
            .ParseText(code, new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.None))
            .GetRoot();

        var rows = new List<SyntaxRow>(512);
        AppendNode(rows, root, parentIndex: -1, depth: 0);
        return new SyntaxTreeSnapshot(rows) { Truncated = rows.Count >= MaxRows };
    }

    private static void AppendNode(List<SyntaxRow> rows, SyntaxNode node, int parentIndex, int depth)
    {
        if (rows.Count >= MaxRows)
        {
            return;
        }

        var index = rows.Count;
        var children = node.ChildNodesAndTokens();
        rows.Add(new SyntaxRow(
            index,
            parentIndex,
            depth,
            node.Kind().ToString(),
            PropertyNameOf(node),
            node.Span.Start,
            node.Span.Length,
            string.Empty,
            IsToken: false,
            IsTrivia: false,
            IsMissing: node.IsMissing,
            node.RawKind,
            children.Count)
        {
            // 与参考程序一致：节点用 Roslyn 类型名（CompilationUnitSyntax），标记用 Kind 名（IdentifierToken）。
            TypeName = node.GetType().Name,
        });

        foreach (var child in children)
        {
            if (rows.Count >= MaxRows)
            {
                return;
            }

            if (child.IsToken)
            {
                AppendToken(rows, child.AsToken(), node, index, depth + 1);
            }
            else if (child.AsNode() is { } childNode)
            {
                AppendNode(rows, childNode, index, depth + 1);
            }
        }
    }

    private static void AppendToken(
        List<SyntaxRow> rows,
        SyntaxToken token,
        SyntaxNode parent,
        int parentIndex,
        int depth)
    {
        var index = rows.Count;
        rows.Add(new SyntaxRow(
            index,
            parentIndex,
            depth,
            token.Kind().ToString(),
            PropertyNameOf(token, parent),
            token.Span.Start,
            token.Span.Length,
            Preview(Escape(token.Text)),
            IsToken: true,
            IsTrivia: false,
            IsMissing: token.IsMissing,
            token.RawKind,
            ChildCount: token.LeadingTrivia.Count + token.TrailingTrivia.Count));

        foreach (var trivia in token.LeadingTrivia)
        {
            AppendTrivia(rows, trivia, index, depth + 1, "Lead");
        }

        foreach (var trivia in token.TrailingTrivia)
        {
            AppendTrivia(rows, trivia, index, depth + 1, "Trail");
        }
    }

    private static void AppendTrivia(
        List<SyntaxRow> rows,
        SyntaxTrivia trivia,
        int parentIndex,
        int depth,
        string propertyName)
    {
        if (rows.Count >= MaxRows)
        {
            return;
        }

        var text = trivia.Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia
            ? string.Empty
            : Preview(Escape(trivia.ToString()));

        rows.Add(new SyntaxRow(
            rows.Count,
            parentIndex,
            depth,
            trivia.Kind().ToString(),
            propertyName,
            trivia.Span.Start,
            trivia.Span.Length,
            text,
            IsToken: false,
            IsTrivia: true,
            IsMissing: false,
            trivia.RawKind,
            ChildCount: 0));
    }

    /// <summary>根节点没有属性名；其余节点通过父对象的属性反向匹配得到角色名。</summary>
    private static string PropertyNameOf(SyntaxNode node)
    {
        var parent = node.Parent;
        return parent is null ? string.Empty : FindPropertyName(parent, node, node.Kind());
    }

    private static string PropertyNameOf(SyntaxToken token, SyntaxNode parent) =>
        FindPropertyName(parent, token, token.Kind());

    private static string FindPropertyName(SyntaxNode parent, SyntaxNodeOrToken child, SyntaxKind fallback)
    {
        foreach (var property in PropertyCache.GetOrAdd(parent.GetType(), CollectProperties))
        {
            object? value;
            try
            {
                value = property.GetValue(parent);
            }
            catch (TargetInvocationException)
            {
                continue;
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            switch (value)
            {
                case SyntaxNode node when !child.IsToken && ReferenceEquals(node, child.AsNode()):
                    return property.Name;
                case SyntaxToken token when child.IsToken && token.Equals(child.AsToken()):
                    return property.Name;
                case SyntaxNodeOrToken pair when pair == child:
                    return property.Name;
            }
        }

        return fallback.ToString();
    }

    private static PropertyInfo[] CollectProperties(Type type) => type
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(property => property.CanRead && property.GetIndexParameters().Length == 0)
        .Where(property =>
            property.PropertyType == typeof(SyntaxToken)
            || property.PropertyType == typeof(SyntaxNodeOrToken)
            || typeof(SyntaxNode).IsAssignableFrom(property.PropertyType))
        .ToArray();

    private static string Escape(string text) => text
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal)
        .Trim();

    private static string Preview(string text) =>
        text.Length <= MaxTextLength ? text : text[..(MaxTextLength - 3)] + "...";
}
