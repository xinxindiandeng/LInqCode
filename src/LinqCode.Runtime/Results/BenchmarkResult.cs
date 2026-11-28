namespace LinqCode.Runtime.Results;

/// <summary><c>Util.Benchmark</c> 的返回值：Dump 出来就是一行可读的耗时统计。</summary>
public sealed record BenchmarkResult(string Name, int Iterations, double TotalMilliseconds)
{
    /// <summary>单次平均耗时（毫秒）。</summary>
    public double AverageMilliseconds => TotalMilliseconds / Math.Max(1, Iterations);

    public override string ToString() =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{Name}：{AverageMilliseconds:F4} ms × {Iterations} 次（合计 {TotalMilliseconds:F1} ms）");
}
