using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Runtime.Compilation;

public sealed partial class RoslynQueryCompiler : IQueryCompiler
{
    // 产物落地：内存里 emit 出 dll/pdb，再原子写到缓存目录。
    private static (EmitResult Result, MemoryStream Dll, MemoryStream? Pdb) CompileGenerated(
        GeneratedQuery generated,
        IReadOnlyList<MetadataReference> references,
        CompileOptions options,
        LanguageVersion languageVersion,
        string assemblyName,
        string sourcePath,
        CancellationToken cancellationToken)
    {
        var parseOptions = new CSharpParseOptions(
            languageVersion,
            kind: generated.IsScript ? SourceCodeKind.Script : SourceCodeKind.Regular,
            preprocessorSymbols: options.Defines);
        var syntaxTree = CSharpSyntaxTree.ParseText(
            generated.Source,
            parseOptions,
            path: sourcePath,
            encoding: Encoding.UTF8,
            cancellationToken: cancellationToken);

        var compilationOptions = new CSharpCompilationOptions(
            generated.IsProgram || generated.IsScript ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
            scriptClassName: generated.IsScript ? ScriptQueryGenerator.ScriptClassName : null,
            optimizationLevel: options.Optimize ? OptimizationLevel.Release : OptimizationLevel.Debug,
            nullableContextOptions: NullableContextOptions.Enable,
            deterministic: true,
            allowUnsafe: true,
            concurrentBuild: true);

        var compilation = CSharpCompilation.Create(assemblyName, new[] { syntaxTree }, references, compilationOptions);

        var dllStream = new MemoryStream();
        var pdbStream = options.EmitPdb ? new MemoryStream() : null;
        // 调试目录必须记录实际落盘的 PDB 名称，否则 netcoredbg 找不到符号、断点无法绑定。
        var emitOptions = new EmitOptions(
            debugInformationFormat: DebugInformationFormat.PortablePdb,
            pdbFilePath: "query.pdb");

        var emitResult = compilation.Emit(
            dllStream,
            pdbStream,
            options: emitOptions,
            cancellationToken: cancellationToken);

        return (emitResult, dllStream, pdbStream);
    }

    private static void WriteAtomic(string path, MemoryStream content)
    {
        // 临时名带随机后缀：同一份查询在两个窗口/进程同时编译时，固定 ".tmp" 会让
        // 后到的那次撞上 FileShare.None 抛 IOException（AtomicFile 就是 Guid 后缀的做法）。
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                content.Position = 0;
                content.CopyTo(file);
                file.Flush(flushToDisk: true);
            }

            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                try
                {
                    File.Delete(tmp);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 清理失败不影响编译结果：下次同键还会命中已有产物。
                }
            }
        }
    }
}
