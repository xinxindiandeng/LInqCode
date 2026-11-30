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
    // 引用装配：运行时引用路径 → 元数据引用 → 平台引用；缺引用时给出的补装提示。
    private IReadOnlyList<MetadataReference> BuildReferences(CompileOptions options, out IReadOnlyList<string> missing)
    {
        // 查询指定了本机已安装的 .NET 版本时，用该版本的引用程序集编译；没有对应包则回退到宿主运行时。
        var runtimeReferences = RuntimeReferencePacks.TryLoad(options.RuntimeVersion);
        var extra = ReferenceResolver.Resolve(options, out missing, includePlatformReferences: runtimeReferences is null);
        var platform = runtimeReferences ?? _platformReferences.Value;
        var result = new List<MetadataReference>(platform.Count + extra.Count);
        result.AddRange(platform);
        result.AddRange(extra);
        return result;
    }

    private static IReadOnlyList<string> ResolveRuntimeReferencePaths(CompileOptions options)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        foreach (var reference in options.AdditionalReferences)
        {
            var path = ReferenceResolver.ResolveReferencePath(reference, options.QueryDirectory);
            if (File.Exists(path) && IsManagedAssemblyPath(path) && seen.Add(path))
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    private static bool IsManagedAssemblyPath(string path) =>
        string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> BuildMissingOptions(CompileOptions options)
    {
        if (options.AdditionalReferences.Count == 0)
        {
            return Array.Empty<string>();
        }

        // 判定必须与真正解析时同口径：`<Reference>libs/foo.dll</Reference>` 是相对查询目录的，
        // 直接 File.Exists 会把它当成「缺失」而误报。占位符（<%…%>）不是路径，直接跳过。
        return options.AdditionalReferences
            .Where(reference => !reference.StartsWith('<'))
            .Where(reference => !File.Exists(ReferenceResolver.ResolveReferencePath(reference, options.QueryDirectory)))
            .ToArray();
    }

    private static IReadOnlyList<MetadataReference> CreatePlatformReferences()
    {
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (string.IsNullOrEmpty(tpa))
        {
            return Array.Empty<MetadataReference>();
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var references = new List<MetadataReference>();
        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!seen.Add(Path.GetFileName(path)))
            {
                continue;
            }

            // 无 deps.json 时 TPA 会包含程序目录下的原生库，Roslyn 只接受带元数据的程序集。
            if (!MetadataReferenceCache.IsManagedAssembly(path))
            {
                continue;
            }

            try
            {
                references.Add(MetadataReferenceCache.Create(path));
            }
            catch (IOException)
            {
                // 跳过暂不可读的运行时程序集
            }
            catch (BadImageFormatException)
            {
                // 原生库
            }
        }

        return references;
    }
}
