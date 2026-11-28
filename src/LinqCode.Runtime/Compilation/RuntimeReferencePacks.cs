using LinqCode.Abstractions.Execution;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Compilation;

/// <summary>按查询选定的 .NET 版本，取本机 dotnet 的引用程序集包（packs/Microsoft.NETCore.App.Ref）编译。</summary>
/// <remarks>
/// 目录定位统一走 <see cref="RuntimeInventory"/>：编译器与工具栏下拉必须以同一份清单为准，
/// 否则会出现"下拉里选得到、编译时找不到包，静默回退到宿主引用"——选了个假版本还看不出来。
/// </remarks>
internal static class RuntimeReferencePacks
{
    /// <summary>返回指定主次版本（如 "8.0"）的引用集合；本机未安装对应引用包时返回 null。</summary>
    public static IReadOnlyList<MetadataReference>? TryLoad(string? runtimeVersion)
    {
        if (string.IsNullOrWhiteSpace(runtimeVersion)
            || RuntimeInventory.FindReferenceDirectory(runtimeVersion) is not { } directory)
        {
            return null;
        }

        var references = new List<MetadataReference>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.dll"))
        {
            try
            {
                references.Add(MetadataReferenceCache.Create(path));
            }
            catch (IOException)
            {
                // 跳过暂不可读的引用程序集
            }
            catch (BadImageFormatException)
            {
                // 原生库不是托管引用
            }
        }

        return references.Count == 0 ? null : references;
    }
}
