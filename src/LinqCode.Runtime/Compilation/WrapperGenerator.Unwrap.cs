using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

// 反向解析：从已有 Main 里取回方法体，供切回 Statement(s)/Expression 时继续执行。
public static partial class WrapperGenerator
{
    /// <summary>
    /// 非 Program 模式按语法删掉 <c>Main</c> 声明、保留方法体：切回 Statement(s)/Expression 后
    /// 同一段代码继续执行，而不是留下一个没人调用的局部函数。删掉的字符用等量换行补回，行号不变。
    /// </summary>
    /// <remarks>ponytail: 只内联无参、void 的 Main；带 args 或返回值的写法内联会改变语义，保持原样。</remarks>
    internal static string UnwrapMain(string code)
    {
        var root = Parse(code);
        foreach (var member in root.Members)
        {
            SyntaxNode declaration = member is GlobalStatementSyntax global ? global.Statement : member;
            if (declaration is not (LocalFunctionStatementSyntax or MethodDeclarationSyntax))
            {
                continue;
            }

            var name = declaration switch
            {
                LocalFunctionStatementSyntax function => function.Identifier.ValueText,
                MethodDeclarationSyntax method => method.Identifier.ValueText,
                _ => string.Empty,
            };
            if (name != "Main")
            {
                continue;
            }

            var body = declaration switch
            {
                LocalFunctionStatementSyntax function => function.Body,
                MethodDeclarationSyntax method => method.Body,
                _ => null,
            };
            var parameterCount = declaration switch
            {
                LocalFunctionStatementSyntax function => function.ParameterList.Parameters.Count,
                MethodDeclarationSyntax method => method.ParameterList.Parameters.Count,
                _ => 0,
            };
            var returnType = declaration switch
            {
                LocalFunctionStatementSyntax function => NormalizeReturnType(function.ReturnType),
                MethodDeclarationSyntax method => NormalizeReturnType(method.ReturnType),
                _ => string.Empty,
            };
            if (body is null || parameterCount != 0 || returnType != "void")
            {
                return code;
            }

            var first = body.Statements.FirstOrDefault();
            var bodyStart = first?.SpanStart ?? body.OpenBraceToken.Span.End;
            var bodyEnd = body.Statements.LastOrDefault()?.Span.End ?? body.OpenBraceToken.Span.End;
            var replacement = new string('\n', CountNewlines(code, declaration.SpanStart, bodyStart))
                + code[bodyStart..bodyEnd]
                + new string('\n', CountNewlines(code, bodyEnd, declaration.Span.End));
            return code[..declaration.SpanStart] + replacement + code[declaration.Span.End..];
        }

        return code;
    }

    /// <summary>Span/ReadOnlySpan 是 ref struct，不能作字段；Program 模式只能把它们留在 Main 里。</summary>
    internal static bool IsSpanLike(TypeSyntax type) => type switch
    {
        GenericNameSyntax generic => generic.Identifier.ValueText is "Span" or "ReadOnlySpan",
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText is "Span" or "ReadOnlySpan",
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText is "Span" or "ReadOnlySpan",
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText is "Span" or "ReadOnlySpan",
        _ => false,
    };
}
