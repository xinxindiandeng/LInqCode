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
    private async Task<RenameResult> RenameAsyncCore(
        DocumentSnapshot snapshot,
        int position,
        string newName,
        CancellationToken cancellationToken)
    {
        if (!SyntaxFacts.IsValidIdentifier(newName))
        {
            return RenameResult.Failure($"{newName} 不是有效的标识符。");
        }

        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return RenameResult.Failure("当前位置没有可重命名的符号。");
        }

        var document = CreateWorkspaceDocument(context);
        var symbol = await ResolveSymbolAsync(context, document, position, cancellationToken).ConfigureAwait(false);

        if (symbol is null || symbol is INamespaceSymbol || symbol is ITypeParameterSymbol)
        {
            return RenameResult.Failure("当前位置没有可重命名的符号。");
        }

        if (symbol is IMethodSymbol { MethodKind: not MethodKind.Ordinary and not MethodKind.ReducedExtension })
        {
            return RenameResult.Failure("构造函数、访问器与运算符不支持重命名。");
        }

        if (!symbol.Locations.Any(location => location.IsInSource))
        {
            return RenameResult.Failure("只能重命名当前脚本中定义的符号。");
        }

        var spans = new HashSet<TextSpan>(symbol.Locations.Where(location => location.IsInSource).Select(location => location.SourceSpan));
        var referenced = await SymbolFinder
            .FindReferencesAsync(symbol, document.Project.Solution, cancellationToken)
            .ConfigureAwait(false);

        foreach (var reference in referenced)
        {
            foreach (var location in reference.Definition.Locations)
            {
                if (location.IsInSource)
                {
                    spans.Add(location.SourceSpan);
                }
            }

            foreach (var location in reference.Locations)
            {
                if (location.Location.IsInSource)
                {
                    spans.Add(location.Location.SourceSpan);
                }
            }
        }

        var edits = new List<TextEdit>();
        foreach (var span in spans.OrderBy(span => span.Start))
        {
            if (span.Start < context.CodeStart || span.End > context.CodeEnd)
            {
                continue;
            }

            edits.Add(new TextEdit(span.Start - context.CodeStart, span.Length, newName));
        }

        return edits.Count == 0
            ? RenameResult.Failure("没有找到可重命名的引用。")
            : new RenameResult(true, edits);
    }

    private async Task<IReadOnlyList<SourceRange>> FindReferencesAsyncCore(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        if (context.Document.Code.Length == 0)
        {
            return Array.Empty<SourceRange>();
        }

        var document = CreateWorkspaceDocument(context);
        var symbol = await ResolveSymbolAsync(context, document, position, cancellationToken).ConfigureAwait(false);
        if (symbol is null || symbol is INamespaceSymbol)
        {
            return Array.Empty<SourceRange>();
        }

        var referenced = await SymbolFinder
            .FindReferencesAsync(symbol, document.Project.Solution, cancellationToken)
            .ConfigureAwait(false);

        // 只要用户代码里的引用：生成源码的包装层（Program/Main 等）引用的是当前脚本的调用点，
        // 那些偏移换算回文档会重叠到同一行，展示出来只会是噪音。
        var ranges = new HashSet<SourceRange>();
        foreach (var reference in referenced)
        {
            foreach (var location in reference.Locations)
            {
                if (!location.Location.IsInSource)
                {
                    continue;
                }

                var span = location.Location.SourceSpan;
                if (span.Start < context.CodeStart || span.End > context.CodeEnd)
                {
                    continue;
                }

                ranges.Add(new SourceRange(span.Start - context.CodeStart, span.Length));
            }
        }

        return ranges.OrderBy(range => range.Start).ToList();
    }

    /// <summary>把光标处解析成符号：重命名与查找引用共用，避免两条路径对"这是哪个符号"给出不同答案。</summary>
    private async Task<ISymbol?> ResolveSymbolAsync(
        SemanticContext context,
        Document document,
        int position,
        CancellationToken cancellationToken)
    {
        position = Math.Clamp(position, 0, context.Document.Code.Length - 1);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return null;
        }

        var token = root.FindToken(ToGenerated(context, position));
        if (token.Parent is null)
        {
            return null;
        }

        return semanticModel.GetSymbolInfo(token.Parent, cancellationToken).Symbol
            ?? semanticModel.GetDeclaredSymbol(token.Parent, cancellationToken);
    }
}
