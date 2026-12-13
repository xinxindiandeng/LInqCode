using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;

namespace LinqCode.Abstractions.Semantic;

/// <summary>
/// 编辑器语义分析用的编译选项：头部引用、NuGet 还原结果与所选运行时必须和真实编译同口径。
/// </summary>
/// <remarks>
/// 【为什么要单独一层】语义分析只认 <see cref="CompileOptions.AdditionalReferences"/> 与
/// <see cref="CompileOptions.RuntimeVersion"/>。任一前端忘了带这两样，就会出现「能跑但编辑器一路红线」
/// 或「按宿主运行时误报」；WPF 与 Arc 都从这里取，避免两端各写一套后又漂移。
/// </remarks>
public static class SemanticCompileOptions
{
    /// <summary>
    /// 合成语义分析的编译选项。
    /// </summary>
    /// <param name="header">查询头部（<c>&lt;Reference&gt;</c> / <c>&lt;GACReference&gt;</c> / 运行时版本）。</param>
    /// <param name="queryDirectory">查询所在目录，用于解析头部的相对引用；为空时用当前目录。</param>
    /// <param name="restoredReferences">已还原的 NuGet 程序集路径，可以传空。</param>
    /// <param name="runtimeOverride">工具栏覆盖的运行时版本；为空时沿用头部声明。</param>
    public static CompileOptions Create(
        QueryHeader header,
        string? queryDirectory,
        IReadOnlyList<string>? restoredReferences = null,
        string? runtimeOverride = null)
    {
        ArgumentNullException.ThrowIfNull(header);

        return new CompileOptions
        {
            QueryDirectory = string.IsNullOrWhiteSpace(queryDirectory)
                ? Environment.CurrentDirectory
                : queryDirectory,
            RuntimeVersion = runtimeOverride ?? header.RuntimeVersion,
            AdditionalReferences = HeaderReferences.Compose(header, restoredReferences),
        };
    }
}
