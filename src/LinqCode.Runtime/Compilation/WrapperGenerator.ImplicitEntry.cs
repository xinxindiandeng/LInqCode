using System.Text;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

// Statements/Expression 模式只写方法声明时的隐式入口：按约定调用 Main / 唯一无参局部函数。
public static partial class WrapperGenerator
{
    private static void AppendImplicitEntry(StringBuilder source, string code, bool isAsync, string? entryPoint = null)
    {
        var root = Parse(code);
        var functions = new List<LocalFunctionStatementSyntax>();
        foreach (var member in root.Members)
        {
            if (member is not GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function })
            {
                return;
            }

            functions.Add(function);
        }

        if (functions.Count == 0)
        {
            return;
        }

        LocalFunctionStatementSyntax? entry;
        if (entryPoint is not null)
        {
            entry = functions.FirstOrDefault(function => function.Identifier.ValueText == entryPoint);
            if (entry is null)
            {
                // 显式选了不存在的入口：报出名字，避免用户以为跑的是 Main。
                source.AppendLine("#line default");
                source.AppendLine($"            throw new global::System.InvalidOperationException(\"找不到入口 {entryPoint}()。\");");
                return;
            }
        }
        else
        {
            entry = functions.FirstOrDefault(
                function => function.Identifier.ValueText == "Main");
            if (entry is null)
            {
                if (functions.Count != 1)
                {
                    return;
                }

                entry = functions[0];
            }
        }

        if (entry.ParameterList.Parameters.Count != 0)
        {
            return;
        }

        var name = entry.Identifier.ValueText;
        var returnType = NormalizeReturnType(entry.ReturnType);
        source.AppendLine("#line default");
        if (returnType == "void")
        {
            source.AppendLine($"            {name}();");
            return;
        }

        if (returnType is "Task" or "ValueTask")
        {
            source.AppendLine(isAsync
                ? $"            await {name}();"
                : $"            {name}().GetAwaiter().GetResult();");
            return;
        }

        if (returnType.StartsWith("Task<", StringComparison.Ordinal)
            || returnType.StartsWith("ValueTask<", StringComparison.Ordinal))
        {
            source.AppendLine(isAsync
                ? $"            _ = await {name}();"
                : $"            _ = {name}().GetAwaiter().GetResult();");
            return;
        }

        source.AppendLine($"            _ = {name}();");
    }
}
