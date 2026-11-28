using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.Performance;

/// <summary>关键路径计时。超出阈值记 Warning，便于定位性能回归。</summary>
public readonly struct PerfScope : IDisposable
{
    private readonly ILogger _logger;
    private readonly string _name;
    private readonly long _start;
    private readonly long _warnMs;

    internal PerfScope(ILogger logger, string name, long warnMs)
    {
        _logger = logger;
        _name = name;
        _warnMs = warnMs;
        _start = Stopwatch.GetTimestamp();
    }

    public void Dispose()
    {
        var elapsed = Stopwatch.GetElapsedTime(_start);
        var level = elapsed.TotalMilliseconds >= _warnMs ? LogLevel.Warning : LogLevel.Debug;
        _logger.Log(level, "{Operation} 耗时 {ElapsedMs:F1} ms", _name, elapsed.TotalMilliseconds);
    }
}

public static class PerfProbe
{
    public static PerfScope Measure(this ILogger logger, string name, long warnMs = 500) =>
        new(logger, name, warnMs);
}
