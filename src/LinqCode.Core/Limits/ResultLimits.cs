namespace LinqCode.Core.Limits;

/// <summary>结果对象图上限。可按会话覆盖，避免大对象拖垮进程。</summary>
public sealed class ResultLimits
{
    public static ResultLimits Default { get; } = new();

    public int MaxStringLength { get; init; } = 1_000_000;

    public int MaxDepth { get; init; } = 20;

    public int MaxElements { get; init; } = 1000;

    public string Clamp(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length <= MaxStringLength)
        {
            return value;
        }

        return value[..MaxStringLength] + $"…（已截断，原长度 {value.Length} 字符）";
    }
}
