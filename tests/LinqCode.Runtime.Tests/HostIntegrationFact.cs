using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 需要真实 <c>LinqCode.Host</c> 构建产物的集成测试：产物缺失时标记 Skip。
/// </summary>
/// <remarks>
/// 这类测试以前靠 <c>if (宿主路径 is null) return;</c> 静默跳过——绿得和真跑过一样，
/// 一旦宿主工程构建失败反而没人发现。缺失必须是可见的 Skip。
/// </remarks>
internal sealed class HostIntegrationFactAttribute : FactAttribute
{
    public HostIntegrationFactAttribute()
    {
        if (HostPaths.Executable is null)
        {
            Skip = "未找到 LinqCode.Host 构建产物（先构建解决方案）";
        }
    }
}

/// <summary>宿主可执行文件定位：测试输出目录与宿主工程输出目录同级的 bin 布局。</summary>
internal static class HostPaths
{
    public static string? Executable { get; } = Find();

    private static string? Find()
    {
        var helper = OperatingSystem.IsWindows() ? "LinqCode.Host.exe" : "LinqCode.Host";
        var candidate = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "LinqCode.Host",
            ConfigurationName,
            helper));
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>配置目录名（debug / release），从自身输出目录向上取。</summary>
    private static string ConfigurationName
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
                 directory is not null;
                 directory = directory.Parent)
            {
                if (string.Equals(directory.Name, "debug", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(directory.Name, "release", StringComparison.OrdinalIgnoreCase))
                {
                    return directory.Name;
                }
            }

            return "debug";
        }
    }
}
