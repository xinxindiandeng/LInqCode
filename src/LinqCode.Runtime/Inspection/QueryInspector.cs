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

/// <summary>读取编译产物并构建 C# 1.0 反编译 / IL / 原生视图。只做静态读取，不加载程序集。</summary>
public static partial class QueryInspector
{
    private static readonly string[] IgnoredTypeNames =
    [
        "<Module>",
        "<PrivateImplementationDetails>",
        "Microsoft.CodeAnalysis.EmbeddedAttribute",
        "System.Runtime.CompilerServices.CompilerGeneratedAttribute",
        "System.Runtime.CompilerServices.NullableAttribute",
        "System.Runtime.CompilerServices.NullableContextAttribute",
        "System.Runtime.CompilerServices.RefSafetyRulesAttribute",
    ];

    private static readonly CSharpFormattingOptions Formatting = CreateFormatting();

    public static QueryInspection Inspect(string assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath) || !File.Exists(assemblyPath))
        {
            return new QueryInspection(assemblyPath, [], [$"找不到编译产物：{assemblyPath}"]);
        }

        try
        {
            using var module = ModuleDefinition.ReadModule(
                assemblyPath,
                new ReaderParameters { InMemory = true, ReadSymbols = false });
            using var decompiler = DecompilerSession.Create(assemblyPath);

            var rootTypeName = module.EntryPoint?.DeclaringType?.FullName
                ?? $"{WrapperGenerator.GeneratedNamespace}.{WrapperGenerator.GeneratedType}";

            var types = new List<InspectedType>();
            foreach (var type in module.Types)
            {
                AddType(type, types, decompiler.Decompiler, rootTypeName, hasEntryPoint: module.EntryPoint is not null);
            }

            // 查询主体（根类型）置顶，其次是用户类型，最后是编译器生成类型。
            var ordered = types
                .OrderBy(type => type.FullName == rootTypeName ? 0 : type.IsCompilerGenerated ? 2 : 1)
                .ToArray();

            return new QueryInspection(
                assemblyPath,
                ordered,
                [decompiler.Note ?? "C# 视图由 ILSpy 以 C# 1.0 语法反编译生成。"]);
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            return new QueryInspection(assemblyPath, [], [$"无法读取 IL：{ex.Message}"]);
        }
    }

    private static CSharpFormattingOptions CreateFormatting()
    {
        var formatting = FormattingOptionsFactory.CreateAllman();
        formatting.IndentationString = "     ";
        formatting.SpaceBeforeMethodCallParentheses = true;
        formatting.SpaceBeforeNewParentheses = true;
        formatting.SpaceBeforeConstructorDeclarationParentheses = true;
        return formatting;
    }
}
