using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata.Ecma335;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Metadata;
using LinqCode.Abstractions.Inspection;
using LinqCode.Runtime.Compilation;
using Mono.Cecil;
using Mono.Cecil.Cil;
using EntityHandle = System.Reflection.Metadata.EntityHandle;
using MethodDefinitionHandle = System.Reflection.Metadata.MethodDefinitionHandle;

namespace LinqCode.Runtime.Inspection;

public static partial class QueryInspector
{
    // 方法清单：从 Cecil 元数据取签名，再用反编译器格式化显示名。
    private static IReadOnlyList<InspectedMethod> BuildMethods(
        TypeDefinition type,
        CSharpDecompiler? decompiler,
        bool isRoot,
        bool isTopLevel,
        bool isScriptRoot,
        bool hasEntryPoint)
    {
        var methods = new List<InspectedMethod>();
        foreach (var method in type.Methods)
        {
            if (!method.HasBody)
            {
                continue;
            }

            // demo 的查询根系编译器合成的 Main 包装，不显示隐藏入口与默认构造函数。
            if (isRoot && method.Name == ".ctor")
            {
                continue;
            }

            if (isTopLevel && method.Name == "<Main>")
            {
                continue;
            }

            // 脚本入口由编译器合成 <Main>，<Initialize> 只是顶层变量初始化器，不属于查询逻辑。
            if (isScriptRoot && method.Name == "<Initialize>")
            {
                continue;
            }

            var il = new List<IlLine>(method.Body.Instructions.Count);
            foreach (var instruction in method.Body.Instructions)
            {
                il.Add(new IlLine(
                    instruction.Offset,
                    IlFormatter.FormatLine(instruction),
                    instruction.OpCode.Name,
                    IlFormatter.Operand(instruction)));
            }

            methods.Add(new InspectedMethod(
                method.MetadataToken.ToInt32(),
                IlFormatter.StripArity(type.Name),
                method.Name,
                FormatDisplayName(type, method, isRoot, isTopLevel, isScriptRoot, hasEntryPoint),
                il,
                CSharpRenderer.Render(decompiler, method, il)));
        }

        return isScriptRoot
            ? methods.OrderBy(method => method.Name is "<Main>" or "<Main>$" ? 0 : 1).ToArray()
            : methods;
    }

    private static string FormatDisplayName(
        TypeDefinition type,
        MethodDefinition method,
        bool isRoot,
        bool isTopLevel,
        bool isScriptRoot,
        bool hasEntryPoint)
    {
        // 入口统一显示为 Main：顶层语句的合成入口与包装器的 Run/RunAsync 都是查询的起始方法。
        if ((isTopLevel && method.Name is "<Main>$" or "<Main>")
            || (isScriptRoot && method.Name is "<Main>" or "<Main>$"))
        {
            return "Main ()";
        }

        if (isRoot && !hasEntryPoint && method.IsStatic && method.Parameters.Count == 0
            && method.Name is "Run" or "RunAsync")
        {
            return "Main ()";
        }

        var prefix = isRoot ? string.Empty : IlFormatter.StripArity(type.Name) + ".";
        if (method.Name is ".ctor" or ".cctor")
        {
            return prefix + method.Name;
        }

        var parameters = method.Parameters.Count == 0
            ? string.Empty
            : string.Join(", ", method.Parameters.Select(parameter => IlFormatter.TypeName(parameter.ParameterType)));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{prefix}{method.Name} ({parameters})");
    }
}
