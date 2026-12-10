using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

// 混写拆分的全部判定：是否需要拆、哪些语句提到类级、哪些类型放文件级。
// 这些判定互为前提，任一处改动都必须同时看本文件的其余成员。
public static partial class WrapperGenerator
{
    /// <summary>
    /// 通用 Run 包装只能容纳语句；有用户 using、类型/方法声明，或带访问修饰符的顶层方法时
    /// 必须走成员拆分。后者在语法上会被解析成 GlobalStatement 里的局部函数，单看成员种类会漏判。
    /// 无修饰符的局部函数留在 Run 内即可（还能合法捕获局部变量）。
    /// </summary>
    private static bool NeedsMemberSplit(string code)
    {
        var root = Parse(code);
        if (root.Usings.Count > 0)
        {
            return true;
        }

        foreach (var member in root.Members)
        {
            if (member is not GlobalStatementSyntax global)
            {
                return true;
            }

            if (global.Statement is LocalFunctionStatementSyntax function && HasMemberOnlyModifiers(function.Modifiers))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>局部函数允许 static/async/unsafe/extern；出现其它修饰符说明它其实是 LINQPad 的成员方法。</summary>
    private static bool HasMemberOnlyModifiers(SyntaxTokenList modifiers) =>
        modifiers.Any(token => !token.IsKind(SyntaxKind.StaticKeyword)
            && !token.IsKind(SyntaxKind.AsyncKeyword)
            && !token.IsKind(SyntaxKind.UnsafeKeyword)
            && !token.IsKind(SyntaxKind.ExternKeyword));

    private static bool IsStatementsMain(LocalFunctionStatementSyntax function) =>
        function.Identifier.ValueText == "Main"
        && function.ParameterList.Parameters.Count == 0
        && NormalizeReturnType(function.ReturnType) == "void"
        && function.Body is not null;

    private static bool IsStatementsMain(MethodDeclarationSyntax method) =>
        method.Identifier.ValueText == "Main"
        && method.ParameterList.Parameters.Count == 0
        && NormalizeReturnType(method.ReturnType) == "void"
        && method.Body is not null;

    /// <summary>
    /// LINQPad 的 Statements/Expression 模式允许在语句之后声明类型与命名空间；Roslyn 不允许方法体内的
    /// 类型声明，因此把编译单元级成员提到方法外，语句仍按原行号映射。
    /// </summary>
    private static bool TryGenerateStatementsWithMembers(
        string usings,
        string code,
        bool isAsync,
        string sourcePath,
        string? entryPoint,
        out GeneratedQuery query)
    {
        query = null!;
        var root = Parse(code);
        // 无修饰符的局部函数可以原样留在 Run 里；带访问修饰符的（顶层语法上被解析成局部函数）
        // 在方法体内非法，必须提升成类成员，因此也要走拆分。
        if (root.Usings.Count == 0
            && root.Members.All(member => member switch
            {
                GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function } => !HasMemberOnlyModifiers(function.Modifiers),
                GlobalStatementSyntax => true,
                _ => false,
            }))
        {
            return false;
        }

        var body = new StringBuilder();
        var members = new StringBuilder();
        var fileTypes = new StringBuilder();
        var flattenedMain = false;
        var userUsings = AppendUserUsings(new StringBuilder(), root.Usings, usings);

        foreach (var member in root.Members)
        {
            switch (member)
            {
                // Statements 模式里 Main 只是入口写法：把方法体摊进 Run，否则它会作为成员留下却没人调用。
                case GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function } when IsStatementsMain(function):
                    AppendBodyStatements(body, function.Body!, sourcePath);
                    flattenedMain = true;
                    break;
                // 带访问修饰符的方法在顶层非法，但 LINQPad 允许；只有这类才提升成类成员。
                case GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function } when HasMemberOnlyModifiers(function.Modifiers):
                    AppendMapped(members, function, function, sourcePath);
                    break;
                case GlobalStatementSyntax statement:
                    AppendMapped(body, statement.Statement, statement, sourcePath);
                    break;
                case MethodDeclarationSyntax method when IsStatementsMain(method):
                    AppendBodyStatements(body, method.Body!, sourcePath);
                    flattenedMain = true;
                    break;
                // 类型声明放在查询类外，`file` 类型和扩展方法容器才合法；方法等其余成员必须
                // 放进 QueryRunner 类——放在命名空间外会变成非法的顶层成员（CS8803/CS0106）。
                case BaseTypeDeclarationSyntax:
                case DelegateDeclarationSyntax:
                case NamespaceDeclarationSyntax:
                    AppendMapped(fileTypes, member, member, sourcePath);
                    break;
                default:
                    AppendMapped(members, member, member, sourcePath);
                    break;
            }
        }

        if (!flattenedMain)
        {
            AppendImplicitEntry(body, code, isAsync, entryPoint);
        }

        var source = new StringBuilder();
        source.AppendLine("// <auto-generated/>");
        source.AppendLine("#nullable enable");
        source.Append(usings);
        source.Append(userUsings);
        source.AppendLine($"namespace {GeneratedNamespace}");
        source.AppendLine("{");
        source.AppendLine($"    public static {(isAsync ? string.Empty : "unsafe ")}class {GeneratedType}");
        source.AppendLine("    {");

        var methodName = isAsync ? "RunAsync" : "Run";
        var returnType = isAsync ? "async Task<object?>" : "object?";
        source.AppendLine($"        public static {returnType} {methodName}()");
        source.AppendLine("        {");
        source.Append(body);
        source.AppendLine("            return null;");
        source.AppendLine("        }");
        source.Append(members);
        source.AppendLine("    }");
        source.AppendLine("}");
        source.Append(fileTypes);

        query = new GeneratedQuery(
            source.ToString(),
            $"{GeneratedNamespace}.{GeneratedType}",
            methodName,
            false,
            false);
        return true;
    }

    private static bool TrySplitProgramMembers(
        CompilationUnitSyntax root,
        string usings,
        string sourcePath,
        out StringBuilder members,
        out StringBuilder namespaces,
        out StringBuilder userUsings,
        out List<StatementSyntax> statements)
    {
        members = new StringBuilder();
        namespaces = new StringBuilder();
        userUsings = new StringBuilder();
        statements = [];

        // 纯顶层语句就是 Roslyn 顶层程序（合成的 Program.Main），直接编译即可；
        // 只有混进局部函数/类型等"必须当类成员"的语法时才需要重组成 Main。
        // 空文件/只有注释的文件（Members.Count == 0）走重组路径，才能补出空 Main。
        if (root.Members.Count > 0
            && root.Members.All(member => member is GlobalStatementSyntax { Statement: not LocalFunctionStatementSyntax }))
        {
            return false;
        }

        AppendUserUsings(userUsings, root.Usings, usings);

        foreach (var member in root.Members)
        {
            switch (member)
            {
                case NamespaceDeclarationSyntax namespaceDeclaration:
                    AppendMapped(namespaces, namespaceDeclaration, namespaceDeclaration, sourcePath);
                    break;
                case GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function }:
                    AppendMapped(members, RenameUserMain(function), function, sourcePath);
                    break;
                // Program 模式的顶层变量就是“字段初始化器”（LINQPad 语义）：方法要能访问它们，
                // 且初始化顺序按源码。必须用 static 字段，实例字段初始化器不能引用其它实例字段（CS0236）。
                case GlobalStatementSyntax { Statement: LocalDeclarationStatementSyntax declaration } declarationStatement
                    when !declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)
                    && declaration.Declaration.Type is not IdentifierNameSyntax { Identifier.ValueText: "var" }
                    && !IsSpanLike(declaration.Declaration.Type):
                    var field = declaration.Modifiers.Any(SyntaxKind.ConstKeyword)
                        ? declaration
                        : declaration.AddModifiers(
                            SyntaxFactory.Token(SyntaxKind.StaticKeyword).WithTrailingTrivia(SyntaxFactory.Space));
                    AppendMapped(members, field, declarationStatement, sourcePath);
                    break;
                // 顶层语句按语法插进 Main；整体退回"顶层程序"编译的话，语句之后的类型会触发 CS8803。
                case GlobalStatementSyntax global:
                    statements.Add(global.Statement);
                    break;
                case TypeDeclarationSyntax fileScoped when fileScoped.Modifiers.Any(SyntaxKind.FileKeyword):
                    // file 类型必须定义在文件级，不能嵌套在查询类内部。
                    AppendMapped(namespaces, fileScoped, fileScoped, sourcePath);
                    break;
                case ClassDeclarationSyntax classDeclaration when IsExtensionContainer(classDeclaration):
                    // 扩展方法只能定义在顶级静态类中，Program 模式的嵌套类成员会被 C# 拒绝。
                    AppendMapped(namespaces, classDeclaration, classDeclaration, sourcePath);
                    break;
                case MethodDeclarationSyntax mainMethod when mainMethod.Identifier.ValueText == "Main":
                    AppendMapped(members, RenameUserMain(mainMethod), mainMethod, sourcePath);
                    break;
                case MemberDeclarationSyntax declaration:
                    AppendMapped(members, declaration, declaration, sourcePath);
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    internal static bool IsExtensionContainer(ClassDeclarationSyntax declaration) =>
        declaration.Modifiers.Any(SyntaxKind.StaticKeyword)
        && declaration.Members.OfType<MethodDeclarationSyntax>().Any(method =>
            method.ParameterList.Parameters.FirstOrDefault()?.Modifiers.Any(SyntaxKind.ThisKeyword) == true);

    /// <summary>
    /// 用户写的 Main 改名为 <see cref="UserMainName"/>：生成的入口要占 <c>Main(string[])</c>，
    /// 用户再按标准 .NET 写法声明 <c>Main(string[] args)</c> 就会与本方法 CS0111（static 还会 CS0017）。
    /// </summary>
    /// <remarks>
    /// 代价：Main 体内自递归调用 Main、或别处显式写 <c>Main(...)</c> 会失效。这种写法在 LINQPad 式脚本里
    /// 几乎见不到，换「标准入口可用」值得。行号映射仍按原节点算，诊断位置不变。
    /// </remarks>
    private static SyntaxNode RenameUserMain(LocalFunctionStatementSyntax function) =>
        function.Identifier.ValueText == "Main"
            ? function.WithIdentifier(RenameMainToken(function.Identifier))
            : function;

    private static SyntaxNode RenameUserMain(MethodDeclarationSyntax method) =>
        method.Identifier.ValueText == "Main"
            ? method.WithIdentifier(RenameMainToken(method.Identifier))
            : method;

    private static SyntaxToken RenameMainToken(SyntaxToken identifier) =>
        SyntaxFactory.Identifier(identifier.LeadingTrivia, UserMainName, identifier.TrailingTrivia);
}
