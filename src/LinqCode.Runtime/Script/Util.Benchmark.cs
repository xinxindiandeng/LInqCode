using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

public static partial class Util
{
    // 计时：四个重载只是把名字与委托形态摊平，最终都落到 BenchmarkRunner。
    /// <summary>基准测试：跑 <paramref name="iterations"/> 次并返回平均耗时。</summary>
    public static BenchmarkResult Benchmark(Action action, int iterations = 1000) =>
        BenchmarkRunner.Run("benchmark", action, iterations);

    /// <summary>带标题的基准测试。</summary>
    public static BenchmarkResult Benchmark(string name, Action action, int iterations = 1000) =>
        BenchmarkRunner.Run(name, action, iterations);

    /// <inheritdoc cref="Benchmark(Action, int)"/>
    public static BenchmarkResult Benchmark<T>(Func<T> func, int iterations = 1000) =>
        BenchmarkRunner.Run("benchmark", func, iterations);

    /// <inheritdoc cref="Benchmark(string, Action, int)"/>
    public static BenchmarkResult Benchmark<T>(string name, Func<T> func, int iterations = 1000) =>
        BenchmarkRunner.Run(name, func, iterations);

    /// <summary>运行当前查询里的 xUnit 测试（[Fact]/[Theory]），结果写进结果区。</summary>
    public static void RunTests() => BenchmarkRunner.RunTests();
}
