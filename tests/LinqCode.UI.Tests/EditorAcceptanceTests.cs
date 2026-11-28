using System.Diagnostics;
using ICSharpCode.AvalonEdit.Document;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class EditorAcceptanceTests
{
    [Fact]
    public void KeystrokeLatencyStaysUnder16msForTenThousandLines()
    {
        var text = string.Join("\r\n", Enumerable.Range(0, 10_000).Select(i => $"var value{i} = {i};"));
        var document = new TextDocument(text);
        var random = new Random(42);
        var samples = new List<double>(200);

        for (var i = 0; i < 220; i++)
        {
            var offset = random.Next(0, document.TextLength);
            var watch = Stopwatch.StartNew();
            document.Insert(offset, "x");
            watch.Stop();
            document.Remove(offset, 1);

            if (i >= 20)
            {
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }
        }

        samples.Sort();
        var p95 = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
        Assert.True(p95 < 16, $"10k 行按键 P95={p95:F2} ms，未达到 AC-UI-ED-01");
    }

    [Fact]
    public void ChineseInputRoundTripsAndTracksCaret()
    {
        const string code = "// 中文注释\r\nint 数量 = 1;\r\nConsole.WriteLine(\"你好，世界\" + 数量);";
        var document = new TextDocument();

        document.Insert(0, code);

        Assert.Equal(code, document.Text);
        Assert.Equal(3, document.LineCount);

        var secondLine = document.GetLineByNumber(2);
        Assert.Contains("数量", document.GetText(secondLine.Offset, secondLine.Length), StringComparison.Ordinal);
        Assert.Equal(2, document.GetLineByOffset(secondLine.EndOffset).LineNumber);
    }
}
