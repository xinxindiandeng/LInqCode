namespace Lp.Abstractions.Execution;

public sealed record CompileOptions
{
    public string QueryDirectory { get; init; } = Environment.CurrentDirectory;

    public string? OutputDirectory { get; init; }

    public string Language { get; init; } = "C#";

    public bool Optimize { get; init; }

    public bool EmitPdb { get; init; } = true;

    /// <summary>调试时写入 PDB 的源码路径；必须与实际存在的源文件一致。</summary>
    public string? SourcePath { get; init; }

    public bool Recompile { get; init; }

    public IReadOnlyList<string> AdditionalReferences { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Defines { get; init; } = Array.Empty<string>();

    public string? RuntimeVersion { get; init; }
}
