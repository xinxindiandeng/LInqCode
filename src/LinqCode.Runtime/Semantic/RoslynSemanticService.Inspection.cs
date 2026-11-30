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
    /// <summary>转到定义：当前文档里有的给区间，元数据里的给声明骨架。</summary>
    private DefinitionResult GetDefinition(DocumentSnapshot snapshot, int position, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return DefinitionResult.None;
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var model = context.Compilation.GetSemanticModel(context.Tree);
        return DefinitionResolver.Resolve(
            model,
            context.Tree,
            ToGenerated(context, position),
            code,
            context.CodeStart,
            cancellationToken);
    }

    /// <summary>按文档注释 ID 取一份声明视图（声明窗口里点成员行之后的第二次查询）。</summary>
    /// <remarks>
    /// 【为什么用文档注释 ID】它是 Roslyn 官方给的"可序列化符号标识"（<c>M:System.String.Trim(System.Char[])</c>），
    /// 能跨过 UI 与语义服务之间不引用 Roslyn 的那道边界，也能直接在当前编译的引用集合里反查回符号。
    /// 用"名字 + 参数个数"这类自造键会在重载、泛型构造和显式接口实现上错位。
    /// <para>
    /// 解析不到不视为错误：跨版本引用的 ID、被过滤器剔除的合成符号都可能拿到空，
    /// 上层表现就是"这一行点不动"，比弹一个报错对话框体面。
    /// </para>
    /// </remarks>
    private DefinitionResult DescribeDeclaration(
        DocumentSnapshot snapshot,
        string declarationId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(declarationId))
        {
            return DefinitionResult.None;
        }

        var context = GetContext(snapshot, cancellationToken);
        var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(declarationId, context.Compilation);
        return symbol is null ? DefinitionResult.None : DefinitionResolver.Describe(symbol);
    }

    private QuickInfoResult? GetQuickInfo(DocumentSnapshot snapshot, int position, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return null;
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var root = context.Tree.GetRoot(cancellationToken);
        var token = root.FindToken(ToGenerated(context, position));
        if (token.Span.Length == 0 || token.SpanStart < context.CodeStart || token.Span.End > context.CodeEnd)
        {
            return null;
        }

        var model = context.Compilation.GetSemanticModel(context.Tree);
        var node = token.Parent;
        if (node is null)
        {
            return null;
        }

        var symbol = model.GetSymbolInfo(node, cancellationToken).Symbol
            ?? model.GetDeclaredSymbol(node, cancellationToken);

        if (symbol is null)
        {
            var typeInfo = model.GetTypeInfo(node, cancellationToken);
            symbol = typeInfo.Type ?? typeInfo.ConvertedType;
        }

        if (symbol is null)
        {
            return null;
        }

        return new QuickInfoResult(
            SymbolText.QuickInfoText(symbol),
            token.SpanStart - context.CodeStart,
            token.Span.Length,
            SymbolText.ExtractSummary(symbol),
            SymbolText.KindName(symbol),
            SymbolText.QualifiedName(symbol),
            SymbolText.Container(symbol),
            symbol.ContainingAssembly?.Name);
    }

    /// <summary>
    /// 列出光标所在类型的成员；光标不在类型里时退到脚本里第一个用户声明的类型。
    /// </summary>
    /// <remarks>
    /// 只收用户代码里的声明：包装器生成的方法（Main / Program 等）偏移映射不回文档，
    /// 列出来只会在跳转时落到错误位置。
    /// </remarks>
    private IReadOnlyList<TypeMemberInfo> GetMembers(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var root = context.Tree.GetRoot(cancellationToken);
        var node = root.FindToken(ToGenerated(context, position)).Parent;
        if (node is null)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        var declaration = node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()
            ?? root.DescendantNodes()
                .OfType<BaseTypeDeclarationSyntax>()
                .FirstOrDefault(candidate => DefinitionResolver.TryMapDeclaration(
                    context.Tree,
                    code,
                    context.CodeStart,
                    candidate,
                    cancellationToken,
                    out _));
        if (declaration is null)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        var model = context.Compilation.GetSemanticModel(context.Tree);
        if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        var members = new List<TypeMemberInfo>();
        foreach (var member in type.GetMembers())
        {
            if (member.IsImplicitlyDeclared)
            {
                continue;
            }

            // 属性/事件的访问器（get_Value、add_Changed…）是编译器合成的实现细节，
            // 用户只认属性和事件本身，列出来只会让人以为多了一个方法。
            if (member is IMethodSymbol { AssociatedSymbol: not null })
            {
                continue;
            }

            foreach (var reference in member.DeclaringSyntaxReferences)
            {
                var syntax = reference.GetSyntax(cancellationToken);
                if (syntax.SyntaxTree != context.Tree)
                {
                    continue;
                }

                if (!DefinitionResolver.TryMapDeclaration(
                        context.Tree,
                        code,
                        context.CodeStart,
                        syntax,
                        cancellationToken,
                        out var range))
                {
                    continue;
                }

                members.Add(new TypeMemberInfo(member.Name, SymbolText.KindName(member), range));
                break;
            }
        }

        return members.OrderBy(item => item.Range.Start).ToList();
    }
}
