using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Inspection;

/// <summary>把查询源码渲染为紧凑的 Roslyn 语法树文本（树形连线 + 节点名 + 标记）。</summary>
internal static class SyntaxTreeDumper
{
    private const int MaxLines = 2000;

    public static string Dump(string code)
    {
        var root = Parse(code).GetRoot();
        return Render(root);
    }

    public static string DumpExpression(string code)
    {
        var root = Parse(code).GetRoot();
        var expression = root
            .DescendantNodes()
            .OfType<ExpressionStatementSyntax>()
            .Select(statement => statement.Expression)
            .FirstOrDefault();
        return Render(expression ?? root);
    }

    private static SyntaxTree Parse(string code) =>
        CSharpSyntaxTree.ParseText(
            code,
            new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.None));

    private static string Render(SyntaxNode root)
    {
        var builder = new StringBuilder(4096);
        var lines = 0;
        AppendNode(builder, root, string.Empty, isLast: true, ref lines);
        if (lines >= MaxLines)
        {
            builder.AppendLine("... (语法树已截断)");
        }

        return builder.ToString();
    }

    private static void AppendNode(
        StringBuilder builder,
        SyntaxNode node,
        string prefix,
        bool isLast,
        ref int lines)
    {
        if (lines >= MaxLines)
        {
            return;
        }

        builder.Append(prefix)
            .Append(isLast ? "└─ " : "├─ ")
            .Append(node.Kind());
        var label = Label(node);
        if (label.Length > 0)
        {
            builder.Append("  ").Append(label);
        }

        builder.AppendLine();
        lines++;

        var childPrefix = prefix + (isLast ? "   " : "│  ");
        var children = node.ChildNodesAndTokens();
        for (var index = 0; index < children.Count; index++)
        {
            if (lines >= MaxLines)
            {
                return;
            }

            var child = children[index];
            var lastChild = index == children.Count - 1;
            if (child.IsToken)
            {
                AppendToken(builder, child.AsToken(), childPrefix, lastChild);
                lines++;
            }
            else if (child.AsNode() is { } childNode)
            {
                AppendNode(builder, childNode, childPrefix, lastChild, ref lines);
            }
        }
    }

    private static void AppendToken(
        StringBuilder builder,
        SyntaxToken token,
        string prefix,
        bool isLast)
    {
        builder.Append(prefix)
            .Append(isLast ? "└─ " : "├─ ")
            .Append(token.Kind());
        var text = TokenText(token);
        if (text.Length > 0)
        {
            builder.Append("  ").Append(text);
        }

        builder.AppendLine();
    }

    private static string Label(SyntaxNode node)
    {
        foreach (var token in node.ChildTokens())
        {
            if (token.IsKind(SyntaxKind.IdentifierToken))
            {
                return Preview(token.ValueText);
            }
        }

        if (node is LiteralExpressionSyntax literal)
        {
            return Preview(Escape(literal.Token.Text));
        }

        return string.Empty;
    }

    private static string TokenText(SyntaxToken token)
    {
        var text = Escape(token.Text);
        return string.IsNullOrEmpty(text) ? string.Empty : Preview(text);
    }

    private static string Escape(string text) => text
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string Preview(string text)
    {
        var single = text.Trim();
        return single.Length <= 72 ? single : single[..69] + "...";
    }
}
