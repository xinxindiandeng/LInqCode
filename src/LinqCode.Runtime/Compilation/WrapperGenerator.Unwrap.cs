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
            if (!TryDescribeMain(member, out var declaration, out var body, out var parameterCount, out var returnType))
            {
                continue;
            }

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

    /// <summary>
    /// 脚本里有 <c>Main</c> 但 <see cref="UnwrapMain"/> 展开不了（带参数/带返回值/无方法体）。
    /// </summary>
    /// <remarks>
    /// 命令行 <c>-lang</c> 把 Program 脚本改成语句/表达式时，这类 Main 只会留在脚本类里当普通方法，
    /// 编译能过、运行时什么都不执行 —— 「成功但没有任何输出」比直接报错更难查。
    /// </remarks>
    public static bool HasUninlinableMain(string code) =>
        Parse(code).Members.Any(member =>
            TryDescribeMain(member, out _, out var body, out var parameterCount, out var returnType)
            && (body is null || parameterCount != 0 || returnType != "void"));

    /// <summary>识别成员位置上的 <c>Main</c>（顶层方法或顶层语句里的局部函数）。</summary>
    private static bool TryDescribeMain(
        MemberDeclarationSyntax member,
        out SyntaxNode declaration,
        out BlockSyntax? body,
        out int parameterCount,
        out string returnType)
    {
        SyntaxNode candidate = member is GlobalStatementSyntax global ? global.Statement : member;
        if (candidate is LocalFunctionStatementSyntax or MethodDeclarationSyntax)
        {
            var name = candidate switch
            {
                LocalFunctionStatementSyntax function => function.Identifier.ValueText,
                MethodDeclarationSyntax method => method.Identifier.ValueText,
                _ => string.Empty,
            };
            if (name == "Main")
            {
                declaration = candidate;
                body = candidate switch
                {
                    LocalFunctionStatementSyntax function => function.Body,
                    MethodDeclarationSyntax method => method.Body,
                    _ => null,
                };
                parameterCount = candidate switch
                {
                    LocalFunctionStatementSyntax function => function.ParameterList.Parameters.Count,
                    MethodDeclarationSyntax method => method.ParameterList.Parameters.Count,
                    _ => 0,
                };
                returnType = candidate switch
                {
                    LocalFunctionStatementSyntax function => NormalizeReturnType(function.ReturnType),
                    MethodDeclarationSyntax method => NormalizeReturnType(method.ReturnType),
                    _ => string.Empty,
                };
                return true;
            }
        }

        declaration = member;
        body = null;
        parameterCount = 0;
        returnType = string.Empty;
        return false;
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
