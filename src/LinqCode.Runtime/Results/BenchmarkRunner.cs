using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace LinqCode.Runtime.Results;

/// <summary>
/// <c>Util.Benchmark</c> 的实现：先跑一次热身，再按迭代次数计时。
/// </summary>
/// <remarks>
/// 与 LINQPad 同形态的两个重载：<c>Action</c> 与 <c>Func&lt;T&gt;</c>（后者防止 JIT 把无副作用的调用整段消掉）。
/// </remarks>
internal static class BenchmarkRunner
{
    public static BenchmarkResult Run(string name, Action action, int iterations)
    {
        ArgumentNullException.ThrowIfNull(action);
        iterations = Math.Max(1, iterations);

        action(); // 热身：把类型初始化与 JIT 成本挪出计时区
        var stopwatch = Stopwatch.StartNew();
        for (var index = 0; index < iterations; index++)
        {
            action();
        }

        return new BenchmarkResult(name, iterations, stopwatch.Elapsed.TotalMilliseconds);
    }

    public static BenchmarkResult Run<T>(string name, Func<T> func, int iterations)
    {
        ArgumentNullException.ThrowIfNull(func);
        iterations = Math.Max(1, iterations);

        // 用 volatile 写回结果，避免 Release 下把整个循环当无副作用代码删掉。
        Volatile.Write(ref Sink, func());
        var stopwatch = Stopwatch.StartNew();
        for (var index = 0; index < iterations; index++)
        {
            Volatile.Write(ref Sink, func());
        }

        return new BenchmarkResult(name, iterations, stopwatch.Elapsed.TotalMilliseconds);
    }

    [ThreadStatic]
    private static object? Sink;

    /// <summary>
    /// 运行调用方程序集里的 xUnit 测试（[Fact]/[Theory]）。
    /// </summary>
    /// <remarks>
    /// 不用外部 runner：编译产物已经在宿主进程里，直接反射发现并调用，
    /// 结果按普通文本块写进结果区。找不到 writer 时退化为控制台输出。
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void RunTests()
    {
        var assembly = Assembly.GetCallingAssembly();
        Testing.XunitTestRunner.Run(assembly, text => ResultsWriter.Current?.WriteText(text));
    }
}
