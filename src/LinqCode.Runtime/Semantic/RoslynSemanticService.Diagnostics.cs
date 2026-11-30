using System.Text;
using System.Xml;
using System.Xml.Linq;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Semantic.Completion;
using LinqCode.Runtime.Semantic.Definition;
using LinqCode.Runtime.Semantic.Signature;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic;

public sealed partial class RoslynSemanticService
{
    private IReadOnlyList<DiagnosticInfo> GetDiagnostics(DocumentSnapshot snapshot, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var diagnostics = new List<DiagnosticInfo>();
        foreach (var diagnostic in context.Compilation.GetDiagnostics(cancellationToken))
        {
            if (diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Hidden ||
                !diagnostic.Location.IsInSource)
            {
                continue;
            }

            var span = diagnostic.Location.GetMappedLineSpan();
            if (!span.HasMappedPath || !string.Equals(span.Path, MappedPath, StringComparison.Ordinal))
            {
                continue;
            }

            diagnostics.Add(DiagnosticMapper.Map(diagnostic));
        }

        return diagnostics;
    }

    /// <summary>
    /// 光标处诊断的修复建议：只挑光标所在的那一条（或同一行的那一条），不把全文件的错误都列出来。
    /// </summary>
    private IReadOnlyList<CodeFixInfo> GetCodeFixes(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return Array.Empty<CodeFixInfo>();
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var generated = ToGenerated(context, position);
        var text = context.Tree.GetText(cancellationToken);
        var caretLine = text.Lines.GetLineFromPosition(generated).LineNumber;

        Diagnostic? target = null;
        foreach (var diagnostic in context.Compilation.GetDiagnostics(cancellationToken))
        {
            if (diagnostic.Location.SourceTree != context.Tree ||
                diagnostic.Id is not ("CS0103" or "CS0246" or "CS0168" or "CS0219" or "CS0414"))
            {
                continue;
            }

            var span = diagnostic.Location.SourceSpan;
            if (span.Start < context.CodeStart || span.End > context.CodeEnd)
            {
                continue;
            }

            if (generated >= span.Start && generated <= span.End)
            {
                target = diagnostic;
                break;
            }

            // 光标在行首/行尾时未必落在标识符内，同一行的诊断也算"这里的修复"。
            if (target is null && text.Lines.GetLineFromPosition(span.Start).LineNumber == caretLine)
            {
                target = diagnostic;
            }
        }

        if (target is null)
        {
            return Array.Empty<CodeFixInfo>();
        }

        var root = context.Tree.GetRoot(cancellationToken);
        return target.Id is "CS0168" or "CS0219" or "CS0414"
            ? RemoveUnusedVariableFix(context, root, target)
            : QualifyNameFixes(context, root, target, cancellationToken);
    }

    /// <summary>未解析的名字（CS0103/CS0246）：在引用程序集里找同名公开类型，给出换全限定名的编辑。</summary>
    private static IReadOnlyList<CodeFixInfo> QualifyNameFixes(
        SemanticContext context,
        SyntaxNode root,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var span = diagnostic.Location.SourceSpan;
        var name = root.FindToken(span.Start).ValueText;
        if (string.IsNullOrEmpty(name))
        {
            return Array.Empty<CodeFixInfo>();
        }

        var fixes = new List<CodeFixInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in context.Compilation.References)
        {
            if (context.Compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
            {
                continue;
            }

            // ponytail: 全命名空间树线性扫描，只在名字解析失败时发生，候选够 5 个即停；
            // 若以后大引用集上体感变慢，再按诊断消息里的命名空间预筛。
            foreach (var type in TypesNamed(assembly.GlobalNamespace, name, cancellationToken))
            {
                var qualified = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (!seen.Add(qualified))
                {
                    continue;
                }

                fixes.Add(new CodeFixInfo(
                    CodeFixKind.QualifyName,
                    qualified,
                    new[] { new TextEdit(span.Start - context.CodeStart, span.Length, qualified) }));

                if (fixes.Count >= 5)
                {
                    return fixes;
                }
            }
        }

        return fixes;
    }

    private static IEnumerable<INamedTypeSymbol> TypesNamed(
        INamespaceSymbol container,
        string name,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var member in container.GetMembers(name))
        {
            if (member is INamedTypeSymbol type &&
                type.DeclaredAccessibility == Accessibility.Public &&
                type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface or TypeKind.Enum or TypeKind.Delegate)
            {
                yield return type;
            }
        }

        foreach (var child in container.GetNamespaceMembers())
        {
            foreach (var type in TypesNamed(child, name, cancellationToken))
            {
                yield return type;
            }
        }
    }

    /// <summary>
    /// 未使用的变量（CS0168/CS0219/CS0414）：整行只有这条声明时连行尾一起删掉。
    /// 顶层非 var 声明会被包装器提升成静态字段，所以字段声明也走这里（CS0414）。
    /// </summary>
    private static IReadOnlyList<CodeFixInfo> RemoveUnusedVariableFix(
        SemanticContext context,
        SyntaxNode root,
        Diagnostic diagnostic)
    {
        var span = diagnostic.Location.SourceSpan;
        var statement = root.FindNode(span, getInnermostNodeForTie: true)
            .AncestorsAndSelf()
            .FirstOrDefault(node => node is LocalDeclarationStatementSyntax or FieldDeclarationSyntax);
        if (statement is null)
        {
            return Array.Empty<CodeFixInfo>();
        }

        var mapped = statement.GetLocation().GetMappedLineSpan();
        if (!mapped.HasMappedPath || !string.Equals(mapped.Path, MappedPath, StringComparison.Ordinal))
        {
            return Array.Empty<CodeFixInfo>();
        }

        var code = context.Document.Code;
        var statementStart = OffsetOf(code, mapped.StartLinePosition);
        var statementEnd = OffsetOf(code, mapped.EndLinePosition);
        if (statementStart < 0 || statementEnd < 0)
        {
            return Array.Empty<CodeFixInfo>();
        }

        var lineStart = code.LastIndexOf('\n', Math.Max(0, statementStart - 1)) + 1;
        var lineEnd = code.IndexOf('\n', statementEnd);
        if (lineEnd < 0)
        {
            lineEnd = code.Length;
        }

        var deleteStart = statementStart;
        var deleteEnd = statementEnd;
        if (string.IsNullOrWhiteSpace(code[lineStart..statementStart]) &&
            string.IsNullOrWhiteSpace(code[statementEnd..lineEnd]))
        {
            // 独占一行：把换行一起删掉，避免留下一行空白。
            deleteStart = lineStart;
            deleteEnd = Math.Min(lineEnd + 1, code.Length);
        }

        var detail = root.FindToken(span.Start).ValueText;
        return new[]
        {
            new CodeFixInfo(
                CodeFixKind.RemoveUnusedVariable,
                detail,
                new[] { new TextEdit(deleteStart, deleteEnd - deleteStart, string.Empty) }),
        };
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

        return Math.Min(offset + position.Character, code.Length);
    }
}
