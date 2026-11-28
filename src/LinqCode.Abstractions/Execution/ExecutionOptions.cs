namespace LinqCode.Abstractions.Execution;

public sealed record ExecutionOptions
{
    public bool UseProcessIsolation { get; init; } = true;

    public int SoftCancelMs { get; init; } = 2000;

    public int HardCancelMs { get; init; } = 5000;

    public int HostWarmCount { get; init; } = 1;

    public string? HostPath { get; init; }

    public string? WorkingDirectory { get; init; }

    /// <summary>宿主允许加载程序集的编译缓存目录；为空时使用宿主默认目录。</summary>
    public string? CompileCacheRoot { get; init; }
}
