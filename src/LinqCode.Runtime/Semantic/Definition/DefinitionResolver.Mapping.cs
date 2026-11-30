using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Compilation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class DefinitionResolver
{
    // 源码映射：包装类型 → 用户代码的行列换算。OffsetOf 与 TryMapSpan 必须同片，否则跳转会差一行。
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
