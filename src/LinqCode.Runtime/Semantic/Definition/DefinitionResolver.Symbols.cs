using LinqCode.Abstractions.Semantic;
using LinqCode.Runtime.Compilation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class DefinitionResolver
{
    // 语法位置 → 符号：token 在类型/方法名上要退到父节点，取名字的区间给编辑器做高亮。
    /// <summary>光标 token 对应的符号：先按引用查，再按声明查，最后退到类型信息。</summary>
    private static ISymbol? SymbolAt(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var info = model.GetSymbolInfo(node, cancellationToken);
        if (info.Symbol is { } resolved)
        {
            return resolved;
        }

        // 方法组（`list.Where` 还没写括号）只给候选不给 Symbol，取第一个才会有响应。
        if (info.CandidateSymbols.Length > 0)
        {
            return info.CandidateSymbols[0];
        }

        if (model.GetDeclaredSymbol(node, cancellationToken) is { } declared)
        {
            return declared;
        }

        // `int` 这种预定义类型关键字没有符号信息，但类型信息里有 System.Int32。
        var typeInfo = model.GetTypeInfo(node, cancellationToken);
        return typeInfo.Type ?? typeInfo.ConvertedType;
    }

    /// <summary>
    /// 声明里"名字"的位置，而不是整条声明。
    /// </summary>
    /// <remarks>
    /// 跳到 <c>int Add(int a, int b) =&gt; a + b;</c> 时把整行选中，看起来像"选了代码"而不是"定位到定义"；
    /// 只圈标识符才和 VS/dnSpy 一致，也不会在长声明上把视口滚到看不出重点的位置。
    /// </remarks>
    private static TextSpan NameSpan(SyntaxNode node) => node switch
    {
        LocalFunctionStatementSyntax function => function.Identifier.Span,
        MethodDeclarationSyntax method => method.Identifier.Span,
        BaseTypeDeclarationSyntax type => type.Identifier.Span,
        DelegateDeclarationSyntax declaration => declaration.Identifier.Span,
        PropertyDeclarationSyntax property => property.Identifier.Span,
        VariableDeclaratorSyntax variable => variable.Identifier.Span,
        ParameterSyntax parameter => parameter.Identifier.Span,
        _ => node.Span,
    };
}
