using System.Diagnostics;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Diagnostics.ErrorReporting.Sinks;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.Diagnostics.Tests;

public sealed class DiagnosticsColdStartTests
{
    [Fact]
    public void DiagnosticsInitializationStaysBelowTwentyMilliseconds()
    {
        var directory = Path.Combine(Path.GetTempPath(), "lp-cold-start-" + Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(directory, "errors.jsonl");
        try
        {
            for (var warmup = 0; warmup < 5; warmup++)
            {
                using var reporter = CreateReporter(filePath);
            }

            const int samples = 25;
            var elapsed = new double[samples];
            for (var sample = 0; sample < samples; sample++)
            {
                var start = Stopwatch.GetTimestamp();
                using var reporter = CreateReporter(filePath);
                elapsed[sample] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }

            Array.Sort(elapsed);
            var median = elapsed[samples / 2];
            Assert.True(median < 20, $"诊断初始化中位数 {median:F3} ms 超过 20 ms 目标。");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static ErrorReporter CreateReporter(string filePath) =>
        new(NullLogger<ErrorReporter>.Instance, [new JsonLinesErrorSink(filePath)]);
}
