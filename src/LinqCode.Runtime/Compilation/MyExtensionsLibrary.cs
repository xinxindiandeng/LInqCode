using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;

namespace LinqCode.Runtime.Compilation;

/// <summary>把「My Extensions」脚本编译成程序集，供所有查询共用。</summary>
/// <remarks>
/// 编译入口在 <see cref="RoslynQueryCompiler"/> 内部统一注入，WPF / Arc / CLI 不需要各自接线。
/// 按文件内容哈希缓存产物：改一次扩展库只需重编一次，未改动时直接用缓存。
/// ponytail: 扩展库自己的 NuGet 引用暂不还原（内核没有还原器），
/// 升级路径是把 <c>IPackageRestorer</c> 注入到这里再合成引用。
/// </remarks>
public static class MyExtensionsLibrary
{
    private static readonly object Gate = new();
    private static readonly AsyncLocal<bool> Compiling = new();
    private static string? _cachedKey;
    private static string? _cachedAssemblyPath;
    private static IReadOnlyList<string> _cachedNamespaces = Array.Empty<string>();

    /// <summary>正在编译扩展库自身：编译器据此跳过注入，避免递归。</summary>
    public static bool IsCompilingSelf => Compiling.Value;

    /// <summary>尝试取得扩展库产物；脚本不存在或编译失败时为 false（不影响查询编译）。</summary>
    public static bool TryGetCompiledAssembly(out string assemblyPath, out IReadOnlyList<string> namespaces)
    {
        assemblyPath = string.Empty;
        namespaces = Array.Empty<string>();

        string source;
        string path;
        try
        {
            path = MyExtensionsPaths.FilePath;
            if (!File.Exists(path))
            {
                return false;
            }

            source = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var key = Hash(source);
        lock (Gate)
        {
            if (string.Equals(_cachedKey, key, StringComparison.Ordinal)
                && _cachedAssemblyPath is { } cached
                && File.Exists(cached))
            {
                assemblyPath = cached;
                namespaces = _cachedNamespaces;
                return true;
            }

            var compiled = Compile(source, key, Path.GetDirectoryName(path) ?? Environment.CurrentDirectory);
            if (compiled is null)
            {
                return false;
            }

            _cachedKey = key;
            _cachedAssemblyPath = compiled.Value.Path;
            _cachedNamespaces = compiled.Value.Namespaces;
            assemblyPath = _cachedAssemblyPath;
            namespaces = _cachedNamespaces;
            return true;
        }
    }

    private static (string Path, IReadOnlyList<string> Namespaces)? Compile(
        string source,
        string key,
        string queryDirectory)
    {
        QueryDocument document;
        try
        {
            document = QueryDocument.Parse(source);
        }
        catch (QueryParseException)
        {
            return null;
        }

        var cacheRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LinqCode",
            "Cache",
            "myextensions");
        var outputDirectory = Path.Combine(cacheRoot, key);
        var assemblyPath = Path.Combine(outputDirectory, "query.dll");

        var startedCompile = false;
        try
        {
            if (!File.Exists(assemblyPath))
            {
                startedCompile = true;
                Compiling.Value = true;
                var compiler = new RoslynQueryCompiler(cacheRoot: cacheRoot);
                var result = compiler.CompileAsync(
                        document,
                        new CompileOptions
                        {
                            QueryDirectory = queryDirectory,
                            OutputDirectory = outputDirectory,
                            EmitPdb = false,
                            Optimize = true,
                            Recompile = true,
                        },
                        CancellationToken.None)
                    .ConfigureAwait(false)
                    .GetAwaiter()
                    .GetResult();

                if (!result.IsSuccess || result.Query is null)
                {
                    return null;
                }
            }

            return (assemblyPath, document.Header.Namespaces.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            if (startedCompile)
            {
                Compiling.Value = false;
            }
        }
    }

    private static string Hash(string content)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(sha.GetHashAndReset().AsSpan(0, 8));
    }
}
