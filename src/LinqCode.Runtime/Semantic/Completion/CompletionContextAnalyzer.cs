using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Semantic.Completion;

/// <summary>补全位置决定"给什么候选"：成员、类型、命名空间、特性名或指令。</summary>
public enum CompletionTarget
{
    /// <summary>普通表达式位置：符号 + 关键字 + 片段。</summary>
    Expression,

    /// <summary><c>obj.</c> 之后的成员位置。</summary>
    Member,

    /// <summary>类型位置（<c>new</c> / 变量声明 / 泛型参数 / 基类 / catch 等）。</summary>
    Type,

    /// <summary><c>using</c> 与 <c>namespace</c> 指令里的命名空间位置。</summary>
    Namespace,

    /// <summary>特性方括号内。</summary>
    Attribute,

    /// <summary>预处理指令（<c>#if</c> 等）。</summary>
    Directive,
}

/// <summary>成员访问的左侧：可能是表达式（<c>obj.</c>），也可能是限定名（<c>System.Coll</c>）。</summary>
/// <param name="Expression">对象表达式。</param>
/// <param name="Name">限定名左半部分，交给语义模型解析成命名空间/类型。</param>
public readonly record struct MemberOwner(ExpressionSyntax? Expression, NameSyntax? Name);

/// <summary>一次补全请求的上下文：目标类别、前缀范围、成员访问的宿主。</summary>
/// <param name="Target">候选类别。</param>
/// <param name="Prefix">已输入前缀（已去掉 <c>@</c>）。</param>
/// <param name="PrefixStart">前缀在用户代码中的起始偏移（含 <c>@</c>），也是替换起点。</param>
/// <param name="Suppressed">注释/字符串/禁用文本里，不应弹补全。</param>
/// <param name="Owner">成员访问的宿主；非成员位置为 null。</param>
public sealed record CompletionContext(
    CompletionTarget Target,
    string Prefix,
    int PrefixStart,
    bool Suppressed = false,
    MemberOwner? Owner = null);

/// <summary>
/// 用语法树判断补全上下文。
/// </summary>
/// <remarks>
/// 【关键取舍】不用"看前一个字符"这种文本启发式，而是直接问 Roslyn 当前 token 的祖先：
/// 注释/字符串/禁用文本由 trivia 与 token 种类精确判定，类型位置由类型语法节点的父节点判定。
/// 代价只是几次祖先遍历（微秒级），换来的是没有"在注释里弹一堆类型"这类误报。
/// </remarks>
public static class CompletionContextAnalyzer
{
    public static CompletionContext Analyze(
        SyntaxNode root,
        int position,
        string prefix,
        int prefixStart)
    {
        position = Math.Clamp(position, 0, root.FullSpan.End);
        var normalized = prefix.StartsWith('@') ? prefix[1..] : prefix;

        if (IsInsideDirective(root, position))
        {
            return new CompletionContext(CompletionTarget.Directive, normalized, prefixStart);
        }

        var token = FindTokenBefore(root, position);
        if (token is null)
        {
            return new CompletionContext(CompletionTarget.Expression, normalized, prefixStart);
        }

        if (IsInsideComment(root, position) || IsInsideStringOrChar(token.Value))
        {
            return new CompletionContext(CompletionTarget.Expression, normalized, prefixStart, Suppressed: true);
        }

        if (TryGetOwner(root, token.Value, position, out var owner))
        {
            return new CompletionContext(CompletionTarget.Member, normalized, prefixStart, Owner: owner);
        }

        return new CompletionContext(TargetOf(token.Value), normalized, prefixStart);
    }

    /// <summary>取光标前一个字符所在的 token；文档开头返回 null。</summary>
    private static SyntaxToken? FindTokenBefore(SyntaxNode root, int position)
    {
        if (position <= 0)
        {
            return null;
        }

        var token = root.FindToken(position - 1);
        return token.IsKind(SyntaxKind.EndOfFileToken) ? null : token;
    }

    /// <remarks>
    /// 必须用 <c>findInsideTrivia: false</c>：光标停在 <c>#i</c> 的标识符上时，那个位置属于指令**内部的 token**，
    /// 传 true 只会去找更内层的 trivia（找不到），于是整条指令被漏判。
    /// </remarks>
    private static bool IsInsideDirective(SyntaxNode root, int position)
    {
        if (IsDirective(root.FindTrivia(position, findInsideTrivia: false)))
        {
            return true;
        }

        return position > 0 && IsDirective(root.FindTrivia(position - 1, findInsideTrivia: false));
    }

    private static bool IsDirective(SyntaxTrivia trivia) => trivia.GetStructure() is DirectiveTriviaSyntax;

    private static bool IsInsideComment(SyntaxNode root, int position)
    {
        if (IsCommentTrivia(root.FindTrivia(position, findInsideTrivia: false)))
        {
            return true;
        }

        return position > 0 && IsCommentTrivia(root.FindTrivia(position - 1, findInsideTrivia: false));
    }

    private static bool IsCommentTrivia(SyntaxTrivia trivia) => trivia.Kind() switch
    {
        SyntaxKind.SingleLineCommentTrivia => true,
        SyntaxKind.MultiLineCommentTrivia => true,
        SyntaxKind.SingleLineDocumentationCommentTrivia => true,
        SyntaxKind.MultiLineDocumentationCommentTrivia => true,
        SyntaxKind.DisabledTextTrivia => true,
        _ => false,
    };

    /// <summary>
    /// 字符串/字符字面量里不补全。插值字符串的 <c>{}</c> 洞里是正常表达式，
    /// 那里的 token 是标识符而不是 <c>InterpolatedStringTextToken</c>，所以不会误伤。
    /// </summary>
    private static bool IsInsideStringOrChar(SyntaxToken token) => token.Kind() switch
    {
        SyntaxKind.StringLiteralToken => true,
        SyntaxKind.Utf8StringLiteralToken => true,
        SyntaxKind.SingleLineRawStringLiteralToken => true,
        SyntaxKind.MultiLineRawStringLiteralToken => true,
        SyntaxKind.Utf8SingleLineRawStringLiteralToken => true,
        SyntaxKind.Utf8MultiLineRawStringLiteralToken => true,
        SyntaxKind.CharacterLiteralToken => true,
        SyntaxKind.InterpolatedStringTextToken => true,
        _ => false,
    };

    /// <summary>判断是否 <c>expr.</c> / <c>expr?.</c> / <c>Name.</c> 之后。</summary>
    private static bool TryGetOwner(
        SyntaxNode root,
        SyntaxToken token,
        int position,
        out MemberOwner? owner)
    {
        owner = null;

        if (token.IsKind(SyntaxKind.DotToken))
        {
            owner = OwnerOf(token.Parent);
            return owner is not null;
        }

        if (!token.IsKind(SyntaxKind.IdentifierToken) || token.Span.End < position - 1)
        {
            return false;
        }

        if (!token.GetPreviousToken().IsKind(SyntaxKind.DotToken))
        {
            return false;
        }

        // 光标可能已经落进标识符内部（A.Co|nsole），此时取的是标识符的父节点。
        owner = token.Parent switch
        {
            IdentifierNameSyntax name when name.Parent is MemberAccessExpressionSyntax member && member.Name == name =>
                new MemberOwner(member.Expression, null),
            IdentifierNameSyntax name when name.Parent is MemberBindingExpressionSyntax binding &&
                                          binding.Name == name &&
                                          binding.Parent is ConditionalAccessExpressionSyntax conditional =>
                new MemberOwner(conditional.Expression, null),
            IdentifierNameSyntax name when name.Parent is QualifiedNameSyntax qualified && qualified.Right == name =>
                new MemberOwner(null, qualified.Left),
            _ => OwnerOf(token.Parent),
        };

        return owner is not null;
    }

    private static MemberOwner? OwnerOf(SyntaxNode? node) => node switch
    {
        MemberAccessExpressionSyntax member => new MemberOwner(member.Expression, null),
        MemberBindingExpressionSyntax binding when binding.Parent is ConditionalAccessExpressionSyntax conditional =>
            new MemberOwner(conditional.Expression, null),
        QualifiedNameSyntax qualified => new MemberOwner(null, qualified.Left),
        _ => null,
    };

    /// <summary>判断当前位置是否处在"类型名"槽位。</summary>
    private static CompletionTarget TargetOf(SyntaxToken token)
    {
        // new Console / is / as / typeof( / catch( 之后还没有标识符时，token 就是关键字本身。
        switch (token.Kind())
        {
            case SyntaxKind.NewKeyword when token.Parent is ObjectCreationExpressionSyntax:
            case SyntaxKind.IsKeyword:
            case SyntaxKind.AsKeyword:
            case SyntaxKind.TypeOfKeyword:
            case SyntaxKind.SizeOfKeyword:
            case SyntaxKind.CatchKeyword:
                return CompletionTarget.Type;
        }

        var node = token.Parent;
        if (node is null)
        {
            return CompletionTarget.Expression;
        }

        if (node is TypeArgumentListSyntax)
        {
            return CompletionTarget.Type;
        }

        // 把 A.B.C 收敛成最外层的限定名，再判断它挂在什么语法节点下。
        while (node.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax)
        {
            node = node.Parent;
        }

        return node.Parent switch
        {
            AttributeSyntax => CompletionTarget.Attribute,
            UsingDirectiveSyntax directive => directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                ? CompletionTarget.Type
                : CompletionTarget.Namespace,
            NamespaceDeclarationSyntax or FileScopedNamespaceDeclarationSyntax => CompletionTarget.Namespace,
            ObjectCreationExpressionSyntax creation when creation.Type == node => CompletionTarget.Type,
            VariableDeclarationSyntax declaration when declaration.Type == node => CompletionTarget.Type,
            ParameterSyntax parameter when parameter.Type == node => CompletionTarget.Type,
            PropertyDeclarationSyntax property when property.Type == node => CompletionTarget.Type,
            MethodDeclarationSyntax method when method.ReturnType == node => CompletionTarget.Type,
            LocalFunctionStatementSyntax function when function.ReturnType == node => CompletionTarget.Type,
            CastExpressionSyntax cast when cast.Type == node => CompletionTarget.Type,
            TypeOfExpressionSyntax typeOf when typeOf.Type == node => CompletionTarget.Type,
            DefaultExpressionSyntax defaultExpression when defaultExpression.Type == node => CompletionTarget.Type,
            SizeOfExpressionSyntax sizeOf when sizeOf.Type == node => CompletionTarget.Type,
            CatchDeclarationSyntax catchDeclaration when catchDeclaration.Type == node => CompletionTarget.Type,
            SimpleBaseTypeSyntax => CompletionTarget.Type,
            TypeParameterConstraintClauseSyntax => CompletionTarget.Type,
            ArrayTypeSyntax or NullableTypeSyntax or PointerTypeSyntax or RefTypeSyntax => CompletionTarget.Type,
            DeclarationPatternSyntax or TypePatternSyntax => CompletionTarget.Type,
            _ => CompletionTarget.Expression,
        };
    }
}
