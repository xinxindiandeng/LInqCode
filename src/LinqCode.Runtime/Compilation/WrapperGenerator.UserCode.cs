using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

// 用户代码落盘链：AppendUserCode 写正文、AppendBodyStatements 逐个语句落盘、
// AppendMapped 是唯一的 #line 写入点（行号映射错位只会在这里发生）。
public static partial class WrapperGenerator
{
    private static void AppendUserCode(StringBuilder source, string code, string indent, bool wrapExpression, string sourcePath)
    {
        if (wrapExpression)
        {
            source.AppendLine("            return (");
            source.AppendLine($"#line 1 \"{sourcePath}\"");
            source.AppendLine(code);
            source.AppendLine("#line default");
            source.AppendLine("            );");
            return;
        }

        source.AppendLine($"#line 1 \"{sourcePath}\"");
        source.AppendLine(code);
        source.AppendLine("#line default");
    }

    /// <summary>
    /// LINQPad 的 Statements/Expression 查询允许只写方法声明；此时按约定自动调用 <c>Main</c>，
    /// 或唯一且无参数的局部函数，避免用户看到“编译成功但没有任何输出”。
    /// </summary>
    private static void AppendBodyStatements(StringBuilder body, BlockSyntax block, string sourcePath)
    {
        foreach (var statement in block.Statements)
        {
            AppendMapped(body, statement, statement, sourcePath);
        }
    }

    private static void AppendMapped(StringBuilder builder, SyntaxNode content, SyntaxNode location, string sourcePath)
    {
        var line = location.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        builder.Append("#line ").Append(line).Append(" \"").Append(sourcePath).AppendLine("\"");
        builder.AppendLine(content.WithoutTrivia().ToFullString());
    }
}
