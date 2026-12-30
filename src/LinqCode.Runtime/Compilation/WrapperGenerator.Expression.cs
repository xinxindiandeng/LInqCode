using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

// 表达式判定与自动 Dump 注入：决定整段代码是当表达式返回还是当语句体。
public static partial class WrapperGenerator
{
    /// <summary>
    /// 判断整段代码能否按"表达式"求值；能则给出可直接放进 <c>return (...)</c> 的文本（已去掉尾分号）。
    /// </summary>
    /// <remarks>
    /// 【为什么不能只看结尾有没有分号】旧实现把 <c>1 + 1;</c> 判成"不是表达式"，于是
    /// Expression 模式下它被当语句编译出 CS0201；Statement(s)/Program 模式对整段只有一个
    /// 表达式时同样只报一句 CS0201。用户切一次语言就"运行报错"，根因就在这里。
    /// 反过来，调用/赋值/自增这类**本身可作语句**的表达式必须排除：它们一旦包成
    /// <c>return (...)</c>，<c>x.Dump()</c> 这种 void 调用会因为"无法返回 void"编译失败。
    /// </remarks>
    internal static bool TryExtractExpression(string code, out string expression)
    {
        expression = string.Empty;
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        var candidate = trimmed.EndsWith(';') ? trimmed[..^1].TrimEnd() : trimmed;
        if (candidate.Length == 0)
        {
            return false;
        }

        if (SyntaxFactory.ParseExpression(candidate) is not { ContainsDiagnostics: false } parsed)
        {
            return false;
        }

        // 带分号的调用/赋值/自增按语句走：它们本来就能当语句，且 x.Dump() 这类 void 调用
        // 一旦包成 return 会因"无法返回 void"编译失败。
        // 带分号的 throw 同理：Roslyn 把 `throw new X()` 解析成无诊断的 ThrowExpressionSyntax，
        // 但它不能当语句表达式；若按表达式走会被包成 `return throw …` → CS8115（审计 P2-1）。
        // 不带分号则一律当表达式：Enumerable.Range(1, 3).Sum() 这种"调用但确实要值"的写法
        // 在 Expression 模式下必须能返回结果（单独的 `throw new X()` 也仍是合法的 throw 表达式）。
        if (trimmed.EndsWith(';') && (parsed is ThrowExpressionSyntax || IsStatementExpression(parsed)))
        {
            return false;
        }

        expression = candidate;
        return true;
    }

    /// <summary>能否当语句，且写出来大概率是想要它的值（排除没有副作用的 new / 数组创建）。</summary>
    private static bool IsStatementExpression(ExpressionSyntax expression) =>
        CanBeStatementExpression(expression)
        && expression is not (ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax
            or ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax);

    /// <summary>把不能作语句的表达式语句改写成 <c>(expr).Dump();</c>。</summary>
    /// <remarks>
    /// 只处理 C# 明确禁止作语句的表达式（字面量拼接、查询表达式、标识符等），
    /// 调用、赋值、自增、new、await 原样保留——它们本来就是语句，不能凭空多出一次输出。
    /// 改写不增删行，诊断行号仍与原文件对应。
    /// </remarks>
    internal static string AutoDumpBareExpressions(string code)
    {
        var root = Parse(code);
        if (root.ContainsDiagnostics)
        {
            // 编辑器里输入到一半的代码（如 `map[`）会解析出错误节点，改写会破坏语义补全/签名帮助。
            return code;
        }

        var statements = root.DescendantNodes()
            .OfType<ExpressionStatementSyntax>()
            .Where(statement => statement.Expression is { } expression && !CanBeStatementExpression(expression))
            .ToArray();

        if (statements.Length == 0)
        {
            return code;
        }

        var replaced = root.ReplaceNodes(
            statements,
            (original, _) => SyntaxFactory.ExpressionStatement(
                    SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(
                            SyntaxKind.SimpleMemberAccessExpression,
                            SyntaxFactory.ParenthesizedExpression(original.Expression.WithoutTrivia()),
                            SyntaxFactory.IdentifierName("Dump"))))
                .WithLeadingTrivia(original.GetLeadingTrivia())
                .WithTrailingTrivia(original.GetTrailingTrivia()));

        return replaced.ToFullString();
    }

    /// <summary>
    /// 表达式的返回值本身已经写进结果流，外层不能再自动输出一次。
    /// </summary>
    /// <remarks>
    /// 只看<b>最外层</b>调用（剥掉括号与空条件访问）：<c>42.Dump()</c> 的返回值就是刚写过的那份内容，
    /// 而 <c>xs.Select(x =&gt; x.Dump())</c> 里的 Dump 在 lambda 内、返回值是尚未输出的序列——
    /// 以前按「任意后代含 Dump」判定，整个序列连枚举都没有，输出直接丢了。
    /// <para>
    /// 【已知口径】按方法名判定，不解析符号：脚本自己定义的 <c>Chart</c> / <c>Cmd</c> / <c>Try</c>
    /// 同名方法也会被当成「已输出」。要精确定位得做语义查询，代价与误判面不成比例。
    /// </para>
    /// </remarks>
    internal static bool DumpsItself(string expression) =>
        SyntaxFactory.ParseExpression(expression) is { ContainsDiagnostics: false } parsed
        && OutermostInvocation(parsed) is { } invocation
        && IsSelfWritingInvocation(invocation);

    /// <summary>剥掉括号与 <c>?.</c>，取整段表达式最外层的调用。</summary>
    private static InvocationExpressionSyntax? OutermostInvocation(ExpressionSyntax expression) => expression switch
    {
        InvocationExpressionSyntax invocation => invocation,
        ParenthesizedExpressionSyntax parenthesized => OutermostInvocation(parenthesized.Expression),
        ConditionalAccessExpressionSyntax { WhenNotNull: InvocationExpressionSyntax invocation } => invocation,
        _ => null,
    };

    private static bool IsSelfWritingInvocation(InvocationExpressionSyntax invocation) =>
        CalledName(invocation) is { } name
        && (IsDumpName(name)
            // 先写图表 / 命令输出再返回入参：表达式模式再输出一次就是同一份数据两遍。
            || name is "Chart" or "ChartSecondary" or "Cmd"
            // Util.Try 只在 dumpException=true 时才写异常；仅按返回值是否已写来抑制，
            // 其它调用形态（返回默认值 / 异常对象）必须照常显示。
            || (name is "Try"
                && invocation.ArgumentList.Arguments.Any(argument =>
                    argument.Expression.IsKind(SyntaxKind.TrueLiteralExpression))));

    private static string? CalledName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            // x?.Dump()：接收者在条件访问节点上，这里的调用只是一段成员绑定。
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => null,
        };

    // Dump 系列都会自己写结果流：外层再输出一次就是把同一份内容打印两遍。
    private static bool IsDumpName(string name) => name is "Dump" or "DumpText" or "DumpTell" or "DumpAll";

    /// <summary>C# 规范里允许作为语句的表达式形态（CS0201 白名单）。</summary>
    private static bool CanBeStatementExpression(ExpressionSyntax expression) => expression switch
    {
        AssignmentExpressionSyntax => true,
        InvocationExpressionSyntax => true,
        ObjectCreationExpressionSyntax => true,
        ImplicitObjectCreationExpressionSyntax => true,
        ArrayCreationExpressionSyntax => true,
        ImplicitArrayCreationExpressionSyntax => true,
        PostfixUnaryExpressionSyntax postfix => postfix.IsKind(SyntaxKind.PostIncrementExpression)
            || postfix.IsKind(SyntaxKind.PostDecrementExpression),
        PrefixUnaryExpressionSyntax prefix => prefix.IsKind(SyntaxKind.PreIncrementExpression)
            || prefix.IsKind(SyntaxKind.PreDecrementExpression),
        AwaitExpressionSyntax awaitExpression => CanBeStatementExpression(awaitExpression.Expression),
        ConditionalAccessExpressionSyntax => true,
        _ => false,
    };
}
