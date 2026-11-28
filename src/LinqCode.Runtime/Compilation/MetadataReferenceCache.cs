using System.Collections.Concurrent;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Compilation;

/// <summary>进程内共享的元数据引用缓存，避免语义服务每次按键重建数百个引用。</summary>
internal static class MetadataReferenceCache
{
    private static readonly ConcurrentDictionary<string, MetadataReference> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, bool> ManagedProbeCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 建/取一个元数据引用；有 XML 文档就一并挂上。
    /// </summary>
    /// <remarks>
    /// 文档在这里挂而不是在语义服务里挂：同一份引用对象被编译器与语义服务共用，
    /// 两处各挂一次不会更正确，只会让"编译能过但悬停没解释"这种偏差有地方藏。
    /// 引用按路径缓存，文档也随之一生只有一份。
    /// </remarks>
    public static MetadataReference Create(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return Cache.GetOrAdd(
            fullPath,
            static file => MetadataReference.CreateFromFile(
                file,
                documentation: ReferenceDocumentation.For(file)));
    }

    /// <summary>无 deps.json 时 TPA 会混入程序目录下的原生库，Roslyn 只接受带元数据的文件。</summary>
    /// <remarks>结果按路径缓存：语义服务每次按键都会对同一批 TPA 路径重新探测，
    /// 无缓存意味着每键数百次 <c>File.OpenRead</c>+PEReader。</remarks>
    public static bool IsManagedAssembly(string path) =>
        ManagedProbeCache.GetOrAdd(Path.GetFullPath(path), ProbeManagedAssembly);

    private static bool ProbeManagedAssembly(string fullPath)
    {
        try
        {
            using var stream = File.OpenRead(fullPath);
            using var reader = new PEReader(stream);
            return reader.HasMetadata;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }
}
