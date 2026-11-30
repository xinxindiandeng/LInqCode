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
    // 类型筛选：顶层入口类型、编译器生成类型、显示名去 arity。三个判据决定声明树里出现什么。
    private static void AddType(
        TypeDefinition type,
        List<InspectedType> types,
        CSharpDecompiler? decompiler,
        string rootTypeName,
        bool hasEntryPoint)
    {
        if (IgnoredTypeNames.Contains(type.Name, StringComparer.Ordinal))
        {
            return;
        }

        if (type.Methods.Any(method => method.HasBody))
        {
            var isRoot = string.Equals(type.FullName, rootTypeName, StringComparison.Ordinal);
            // 顶层语句由编译器合成 <Program> 类型与 <Main>$ 方法，两种命名都要视为查询入口。
            var isTopLevel = isRoot && IsTopLevelEntryType(type) && IsCompilerGenerated(type);
            var isScriptRoot = isRoot && type.Name == ScriptQueryGenerator.ScriptClassName;
            types.Add(new InspectedType(
                type.FullName,
                DisplayTypeName(type),
                IsCompilerGenerated(type),
                BuildMethods(type, decompiler, isRoot, isTopLevel, isScriptRoot, hasEntryPoint)));
        }

        foreach (var nested in type.NestedTypes)
        {
            AddType(nested, types, decompiler, rootTypeName, hasEntryPoint);
        }
    }

    private static bool IsTopLevelEntryType(TypeDefinition type) => type.Name is "Program" or "<Program>";

    private static bool IsCompilerGenerated(TypeDefinition type) =>
        type.Name.StartsWith('<')
        || type.CustomAttributes.Any(attribute =>
            attribute.AttributeType.Name == "CompilerGeneratedAttribute");

    private static string DisplayTypeName(TypeDefinition type) => IlFormatter.StripArity(type.Name);
}
