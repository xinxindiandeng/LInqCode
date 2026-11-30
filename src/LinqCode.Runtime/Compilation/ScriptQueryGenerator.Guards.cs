using System.Text;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

internal static partial class ScriptQueryGenerator
{
    // 能不能走脚本形态的判据链：unsafe main、语句/字段/声明是否被脚本宿主接受、不支持的指令。任一条否就退回 global 形态。
    private static bool HasUnsafeMain(string code)
    {
        var root = CSharpSyntaxTree.ParseText(
            code,
            new CSharpParseOptions(LanguageVersion.Preview)).GetRoot();
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Identifier.ValueText == "Main" && method.Modifiers.Any(SyntaxKind.UnsafeKeyword))
            {
                return true;
            }
        }

        foreach (var function in root.DescendantNodes().OfType<LocalFunctionStatementSyntax>())
        {
            if (function.Identifier.ValueText == "Main" && function.Modifiers.Any(SyntaxKind.UnsafeKeyword))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>判断脚本语法能接受这段代码；不能接受时交给旧包装器。</summary>
    private static bool CanUseScript(CompilationUnitSyntax root, string code)
    {
        if (root.Externs.Count > 0 || ContainsUnsupportedDirective(code))
        {
            return false;
        }

        // 脚本类无法声明为 unsafe；顶层函数指针/指针声明会触发 CS0214，交回旧包装器的 unsafe 类。
        if (root.DescendantNodes().Any(node => node is PointerTypeSyntax or FunctionPointerTypeSyntax))
        {
            return false;
        }

        foreach (var member in root.Members)
        {
            switch (member)
            {
                case NamespaceDeclarationSyntax:
                case FileScopedNamespaceDeclarationSyntax:
                    return false;
                case BaseTypeDeclarationSyntax type when type.Modifiers.Any(SyntaxKind.FileKeyword):
                    return false;
                case ClassDeclarationSyntax declaration when WrapperGenerator.IsExtensionContainer(declaration):
                    return false;
                case StructDeclarationSyntax declaration
                    when declaration.Modifiers.Any(SyntaxKind.RefKeyword):
                    return false;
                case FieldDeclarationSyntax field when !CanUseField(field):
                    return false;
                case IncompleteMemberSyntax:
                    return false;
                case GlobalStatementSyntax global when !CanUseGlobal(global.Statement):
                    return false;
            }
        }

        return true;
    }

    private static bool CanUseGlobal(StatementSyntax statement)
    {
        if (statement is not LocalDeclarationStatementSyntax declaration)
        {
            return true;
        }

        return CanUseDeclaration(declaration.Declaration);
    }

    private static bool CanUseField(FieldDeclarationSyntax field) =>
        !field.Modifiers.Any(SyntaxKind.StaticKeyword) && CanUseDeclaration(field.Declaration);

    private static bool CanUseDeclaration(VariableDeclarationSyntax declaration)
    {
        var type = declaration.Type;
        if (type is RefTypeSyntax || WrapperGenerator.IsSpanLike(type))
        {
            return false;
        }

        // var 的类型要到语义阶段才知道；u8 字面量、stackalloc 和显式 Span 构造是样本库里
        // 会落到 ref struct 的三种写法，先在这里回退，避免脚本把局部变量提升成字段。
        var initializer = declaration.Variables
            .Select(variable => variable.Initializer?.Value.ToString() ?? string.Empty)
            .ToArray();
        return !initializer.Any(text =>
            text.Contains("stackalloc", StringComparison.Ordinal)
            || text.Contains("u8", StringComparison.Ordinal)
            || text.Contains("ReadOnlySpan", StringComparison.Ordinal)
            || text.Contains("Span<", StringComparison.Ordinal));
    }

    private static bool ContainsUnsupportedDirective(string code)
    {
        foreach (var line in code.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("#r ", StringComparison.Ordinal)
                || trimmed.StartsWith("#load ", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
