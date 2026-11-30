using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Diagnostics.Redaction;
using LinqCode.Runtime.Results;

namespace LinqCode.Runtime.Execution;

public static partial class QueryExecutor
{
    // 引用解析：单次执行内按名字缓存已加载程序集，避免每行反射都扫一遍。
    /// <summary>查询 ALC 的解析顺序：宿主已加载程序集 → 查询引用路径 → 宿主 deps.json。</summary>
    private sealed class QueryReferenceResolver
    {
        private readonly Dictionary<string, string> _paths;

        /// <summary>
        /// 宿主 Default ALC 里的「简单名 → 程序集」备忘。
        /// Resolve 对每个未命中的依赖都会被调一次，裸扫 <c>Default.Assemblies</c>（数百项）
        /// 再逐个 <c>GetName()</c> 是 O(n·m)；这里把已经找到的结果记住，热路径退化为一次字典查找。
        /// 未命中时仍然扫一遍再补进字典——Default 之后才加载的程序集照样能命中。
        /// </summary>
        private readonly ConcurrentDictionary<string, Assembly> _hostAssemblies =
            new(StringComparer.OrdinalIgnoreCase);

        public QueryReferenceResolver(IReadOnlyList<string> referencePaths)
        {
            _paths = new Dictionary<string, string>(referencePaths.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var path in referencePaths)
            {
                if (!File.Exists(path)
                    || !(string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var name = TryGetAssemblyName(path);
                if (name is not null)
                {
                    _paths.TryAdd(name, path);
                }
            }
        }

        public Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
        {
            if (name.Name is { } simpleName && _hostAssemblies.TryGetValue(simpleName, out var cached))
            {
                return cached;
            }

            foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
            {
                if (string.Equals(assembly.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (name.Name is { } hostName)
                    {
                        _hostAssemblies[hostName] = assembly;
                    }

                    return assembly;
                }
            }

            if (name.Name is { } hostLookup && _paths.TryGetValue(hostLookup, out var path))
            {
                try
                {
                    return context.LoadFromAssemblyPath(path);
                }
                catch (FileLoadException)
                {
                    // 同路径已被并发加载时由再次解析处理。
                }
                catch (BadImageFormatException)
                {
                    // 同名原生库不能作为托管依赖。
                }
            }

            // 还没加载过的宿主依赖（EF Core 这类随应用分发的包）按 deps.json 从程序目录补加载。
            try
            {
                var loaded = AssemblyLoadContext.Default.LoadFromAssemblyName(name);
                if (name.Name is { } loadedName)
                {
                    _hostAssemblies[loadedName] = loaded;
                }

                return loaded;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }

        private static string? TryGetAssemblyName(string path)
        {
            try
            {
                return AssemblyName.GetAssemblyName(path).Name;
            }
            catch (Exception ex) when (ex is IOException or BadImageFormatException or FileLoadException)
            {
                return null;
            }
        }
    }
}
