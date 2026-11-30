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
    // 反编译会话：持有一个 PEFile 与 resolver，Dispose 时释放。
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
