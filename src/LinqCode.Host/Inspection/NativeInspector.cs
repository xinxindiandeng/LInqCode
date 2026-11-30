using System.Reflection;
using System.Runtime.Loader;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Host.Inspection;

/// <summary>在宿主进程内加载编译产物，对指定方法做 JIT 并反汇编本机代码。</summary>
internal static partial class NativeInspector
{
    private const int MaxInstructions = 2048;
    private const int MaxCodeBytes = 8192;

    public static NativeInspectionResult Inspect(NativeInspectionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.AssemblyPath) || !File.Exists(request.AssemblyPath))
        {
            return new NativeInspectionResult([], [$"找不到编译产物：{request.AssemblyPath}"]);
        }

        var fullPath = Path.GetFullPath(request.AssemblyPath);
        var directory = Path.GetDirectoryName(fullPath)!;
        var context = new AssemblyLoadContext("lp-inspect-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        context.Resolving += (_, name) => Resolve(context, directory, name);

        try
        {
            var assembly = context.LoadFromAssemblyPath(fullPath);
            var module = assembly.ManifestModule;
            var symbols = BuildSymbols(assembly);
            var methods = new List<NativeMethodDisassembly>(request.MetadataTokens.Count);
            foreach (var token in request.MetadataTokens)
            {
                methods.Add(Disassemble(module, token, symbols));
            }

            return new NativeInspectionResult(methods, ["原生视图来自当前进程 JIT，仅对当前架构与运行时有效。"]);
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or FileLoadException)
        {
            return new NativeInspectionResult([], [$"无法加载编译产物：{ex.Message}"]);
        }
        finally
        {
            context.Unload();
        }
    }

    private static Assembly? Resolve(AssemblyLoadContext context, string directory, AssemblyName name)
    {
        var candidate = Path.Combine(directory, name.Name + ".dll");
        if (File.Exists(candidate))
        {
            return context.LoadFromAssemblyPath(candidate);
        }

        return AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly => string.Equals(
                assembly.GetName().Name,
                name.Name,
                StringComparison.OrdinalIgnoreCase));
    }
}
