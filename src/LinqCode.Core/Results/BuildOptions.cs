using LinqCode.Core.Limits;

namespace LinqCode.Core.Results;

public sealed record BuildOptions
{
    public int MaxDepth { get; init; } = 20;

    public int MaxElements { get; init; } = 1000;

    public int MaxStringLength { get; init; } = 1_000_000;

    /// <summary>单次对象图的总节点上限：共享子图（如表达式树）会被重复展开，需要硬性上限。</summary>
    public int MaxNodes { get; init; } = 20_000;

    public bool DetectCycles { get; init; } = true;

    public static BuildOptions From(ResultLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return new BuildOptions
        {
            MaxDepth = limits.MaxDepth,
            MaxElements = limits.MaxElements,
            MaxStringLength = limits.MaxStringLength,
        };
    }
}
