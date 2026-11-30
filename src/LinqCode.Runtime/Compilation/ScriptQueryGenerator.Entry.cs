using System.Text;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

internal static partial class ScriptQueryGenerator
{
    // 隐式入口：收集局部函数与脚本方法，拼出对用户最后一段表达式的调用，并把结果交给输出。
    private static string? BuildImplicitEntryCall(string code, CompilationUnitSyntax scriptRoot, string? entryPoint)
    {
        var functions = new List<FunctionShape>();
        CollectLocalFunctions(code, functions);
        if (functions.Count == 0)
        {
            CollectScriptMethods(scriptRoot, functions);
        }

        if (functions.Count == 0)
        {
            return null;
        }

        int index;
        if (entryPoint is not null)
        {
            index = functions.FindIndex(function => function.Name == entryPoint);
            if (index < 0)
            {
                // 菜单选了不存在的入口：直接报出来，比悄悄退回 Main 更容易理解。
                return $"throw new global::System.InvalidOperationException(\"找不到入口 {entryPoint}()。\");";
            }
        }
        else
        {
            index = functions.FindIndex(function => function.Name == "Main");
            if (index < 0)
            {
                if (functions.Count != 1)
                {
                    return null;
                }

                index = 0;
            }
        }

        var entry = functions[index];

        if (entry.ParameterCount != 0)
        {
            return null;
        }

        return entry.ReturnType switch
        {
            "void" => $"{entry.Name}();",
            "Task" or "ValueTask" => $"await {entry.Name}();",
            "Task<" or "ValueTask<" => $"_ = await {entry.Name}();",
            _ => $"_ = {entry.Name}();",
        };
    }

    private static void CollectLocalFunctions(string code, List<FunctionShape> functions)
    {
        var root = CSharpSyntaxTree.ParseText(
            code,
            new CSharpParseOptions(LanguageVersion.Preview)).GetCompilationUnitRoot();
        foreach (var member in root.Members)
        {
            if (member is GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function })
            {
                functions.Add(FunctionShape.From(function.Identifier.ValueText, function.ParameterList, function.ReturnType));
                continue;
            }

            // 任何普通语句或类型都意味着代码不是“只有方法声明”，不能自动补调用。
            if (member is GlobalStatementSyntax or BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            {
                functions.Clear();
                return;
            }
        }
    }

    private static void CollectScriptMethods(CompilationUnitSyntax scriptRoot, List<FunctionShape> functions)
    {
        foreach (var member in scriptRoot.Members)
        {
            if (member is MethodDeclarationSyntax method)
            {
                if (method.Modifiers.Any(token => token.Kind() is SyntaxKind.PublicKeyword
                    or SyntaxKind.PrivateKeyword
                    or SyntaxKind.InternalKeyword
                    or SyntaxKind.ProtectedKeyword))
                {
                    functions.Clear();
                    return;
                }

                functions.Add(FunctionShape.From(method.Identifier.ValueText, method.ParameterList, method.ReturnType));
                continue;
            }

            functions.Clear();
            return;
        }
    }

    private static CompilationUnitSyntax ParseScript(string code) =>
        CSharpSyntaxTree.ParseText(
            code,
            new CSharpParseOptions(LanguageVersion.Preview, kind: SourceCodeKind.Script))
        .GetCompilationUnitRoot();
}
