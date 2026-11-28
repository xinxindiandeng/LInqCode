namespace LinqCode.Abstractions.Execution;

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

    /// <summary>
    /// 指定脚本入口（如 <c>Main3</c>）；为空时沿用「优先 Main，否则唯一函数」的默认规则。
    /// 只影响语句/表达式模式生成包装时补的调用，Program 模式的真实入口不受影响。
    /// </summary>
    public string? EntryPoint { get; init; }
}
