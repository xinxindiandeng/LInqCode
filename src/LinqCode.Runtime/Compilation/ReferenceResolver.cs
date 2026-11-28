using System.Runtime.InteropServices;
using LinqCode.Abstractions.Execution;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Compilation;

/// <summary>收集编译引用：TPA + 宿主 Lp 程序集 + 查询文件声明的额外引用。</summary>
public static class ReferenceResolver
{
    public static IReadOnlyList<MetadataReference> Resolve(
        CompileOptions options,
        out IReadOnlyList<string> missing,
        bool includePlatformReferences = true)
    {
        var paths = new List<string>();
        var missingPaths = new List<string>();

        if (includePlatformReferences)
        {
            var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            if (!string.IsNullOrEmpty(tpa))
            {
                paths.AddRange(tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
            }
        }

        paths.AddRange(Directory.EnumerateFiles(AppContext.BaseDirectory, "LinqCode.*.dll"));

        foreach (var reference in options.AdditionalReferences)
        {
            var path = ResolveReferencePath(reference, options.QueryDirectory);
            if (File.Exists(path))
            {
                paths.Add(path);
            }
            else
            {
                missingPaths.Add(reference);
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var references = new List<MetadataReference>(paths.Count);
        foreach (var path in paths)
        {
            if (!seen.Add(Path.GetFileName(path)))
            {
                continue;
            }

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
                missingPaths.Add(path);
            }
            catch (BadImageFormatException)
            {
                // 原生 dll 不是托管引用，忽略
            }
        }

        missing = missingPaths;
        return references;
    }

    internal static string ResolveReferencePath(string reference, string queryDirectory)
    {
        var path = ExpandRuntimeDirectory(reference);
        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(queryDirectory, path));
    }

    private static string ExpandRuntimeDirectory(string path)
    {
        const string marker = "<RuntimeDirectory>";
        if (path.StartsWith(marker, StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(AppContext.BaseDirectory, path[marker.Length..].TrimStart('\\', '/'));
        }

        return path;
    }

    public static string RuntimeDirectory => RuntimeEnvironment.GetRuntimeDirectory();
}
