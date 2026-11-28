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
public static class QueryInspector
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

    private static CSharpFormattingOptions CreateFormatting()
    {
        var formatting = FormattingOptionsFactory.CreateAllman();
        formatting.IndentationString = "     ";
        formatting.SpaceBeforeMethodCallParentheses = true;
        formatting.SpaceBeforeNewParentheses = true;
        formatting.SpaceBeforeConstructorDeclarationParentheses = true;
        return formatting;
    }

    private static class CSharpRenderer
    {
        public static IReadOnlyList<CSharpLine> Render(
            CSharpDecompiler? decompiler,
            MethodDefinition method,
            IReadOnlyList<IlLine> il)
        {
            if (decompiler is null)
            {
                return [new CSharpLine("   // 无可用反编译器。", null)];
            }

            try
            {
                var handle = MetadataTokens.MethodDefinitionHandle(method.MetadataToken.ToInt32());
                var tree = decompiler.Decompile(new List<EntityHandle> { handle });
                var body = FindBody(tree);
                if (body is null)
                {
                    return [new CSharpLine("   // 该方法没有可显示的语句。", null)];
                }

                var offsets = il.Select(line => line.Offset).ToArray();
                var lines = new List<CSharpLine>();
                var statements = body.Statements.ToList();
                var allStatements = body.Descendants.OfType<Statement>().ToList();
                for (var index = 0; index < statements.Count; index++)
                {
                    var text = statements[index].ToString(Formatting).TrimEnd();
                    var ordinal = allStatements.IndexOf(statements[index]);
                    var statementOffset = MapOffset(ordinal < 0 ? index : ordinal, allStatements.Count, offsets);
                    foreach (var raw in text.Split('\n'))
                    {
                        var line = "   " + raw.TrimEnd('\r');
                        lines.Add(new CSharpLine(line, FindLabelOffset(line) ?? statementOffset));
                    }
                }

                return lines;
            }
            catch (Exception ex) when (ex is DecompilerException or InvalidOperationException
                or ArgumentException or InvalidCastException or NotSupportedException)
            {
                return [new CSharpLine($"   // 无法反编译：{ex.Message}", null)];
            }
        }

        private static BlockStatement? FindBody(AstNode root) => root.Descendants
            .Select(node => node switch
            {
                MethodDeclaration method => method.Body,
                ConstructorDeclaration constructor => constructor.Body,
                DestructorDeclaration destructor => destructor.Body,
                OperatorDeclaration @operator => @operator.Body,
                Accessor accessor => accessor.Body,
                _ => null,
            })
            .FirstOrDefault(body => body is not null);

        private static int? MapOffset(int ordinal, int total, int[] offsets)
        {
            if (offsets.Length == 0)
            {
                return null;
            }

            var index = (int)((long)ordinal * offsets.Length / Math.Max(total, 1));
            return offsets[Math.Clamp(index, 0, offsets.Length - 1)];
        }

        private static int? FindLabelOffset(string text)
        {
            var label = text.AsSpan().Trim();
            return label.Length == 8
                && label.StartsWith("IL_", StringComparison.Ordinal)
                && label[7] == ':'
                && int.TryParse(label[3..7], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var offset)
                    ? offset
                    : null;
        }
    }

    private sealed class DecompilerSession : IDisposable
    {
        private readonly PEFile? _file;

        private DecompilerSession(PEFile? file, CSharpDecompiler? decompiler, string? note)
        {
            _file = file;
            Decompiler = decompiler;
            Note = note;
        }

        public CSharpDecompiler? Decompiler { get; }

        public string? Note { get; }

        public static DecompilerSession Create(string assemblyPath)
        {
            PEFile? file = null;
            try
            {
                file = new PEFile(assemblyPath);
                var resolver = new UniversalAssemblyResolver(assemblyPath, throwOnError: false, DetectTargetFramework());
                var settings = new DecompilerSettings(LanguageVersion.CSharp1)
                {
                    ShowXmlDocumentation = false,
                    UseDebugSymbols = true,
                };
                return new DecompilerSession(file, new CSharpDecompiler(file, resolver, settings), null);
            }
            catch (Exception ex) when (ex is BadImageFormatException or IOException
                or InvalidOperationException or ArgumentException)
            {
                file?.Dispose();
                return new DecompilerSession(null, null, $"C# 反编译不可用：{ex.Message}");
            }
        }

        public void Dispose() => _file?.Dispose();

        private static string? DetectTargetFramework() =>
            typeof(object).Assembly
                .GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?
                .FrameworkName;
    }
}
