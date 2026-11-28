namespace LinqCode.Abstractions.Execution;

/// <summary>编译产物。宿主只依赖这些路径与入口信息执行查询。</summary>
public sealed record CompiledQuery(
    string SourceHash,
    string AssemblyPath,
    string? PdbPath,
    string? EntryTypeName,
    string? EntryMethodName,
    bool IsProgram,
    bool AutoDumpResult,
    IReadOnlyList<DiagnosticInfo> Diagnostics)
{
    /// <summary>用户代码中第一条可执行语句的源码行（1 基）；0 表示无法确定。</summary>
    public int FirstExecutableLine { get; init; }

    /// <summary>查询引用的托管程序集路径；隔离执行时由查询 ALC 按程序集名解析。</summary>
    public IReadOnlyList<string> RuntimeReferencePaths { get; init; } = Array.Empty<string>();
}
