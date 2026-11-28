using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 控制台输出转发：分段实现（IndexOf('\n') + 整段 Append）必须与逐字符实现语义等价。
/// 这是用户代码 stdout 的热路径，改快之后靠这些用例兜住行为。
/// </summary>
public sealed class ConsoleTextWriterTests
{
    [Fact]
    public void WriteSplitsOnNewlinesAndDropsCarriageReturns()
    {
        var chunks = new List<string>();
        var writer = new ConsoleTextWriter(CreateWriter(chunks));

        writer.Write("first\r\nsecond\n\r\nthird");
        writer.Flush();

        Assert.Equal(new[] { "first", "second", "third" }, chunks.ToArray());
    }

    [Fact]
    public void LoneCarriageReturnIsDroppedWithoutBreakingLine()
    {
        var chunks = new List<string>();
        var writer = new ConsoleTextWriter(CreateWriter(chunks));

        writer.Write("a\rb");
        writer.Write("\n");

        Assert.Equal("ab", Assert.Single(chunks));
    }

    [Fact]
    public void ChunkWithoutNewlineStaysBufferedUntilFlush()
    {
        var chunks = new List<string>();
        var writer = new ConsoleTextWriter(CreateWriter(chunks));

        writer.Write("pending");
        Assert.Empty(chunks);

        writer.Flush();
        Assert.Equal("pending", Assert.Single(chunks));
    }

    [Fact]
    public void WriteLineAppendsAndFlushesImmediately()
    {
        var chunks = new List<string>();
        var writer = new ConsoleTextWriter(CreateWriter(chunks));

        writer.WriteLine("done");

        Assert.Equal("done", Assert.Single(chunks));
    }

    [Fact]
    public void ManySegmentsKeepOrderAndContent()
    {
        var chunks = new List<string>();
        var writer = new ConsoleTextWriter(CreateWriter(chunks));

        // 一次大写入里混排 \n 与 \r\n：分段实现最容易在这类输入上漏内容。
        var payload = string.Join("\r\n", Enumerable.Range(0, 200).Select(index => "line" + index));
        writer.Write(payload);
        writer.Flush();

        Assert.Equal(200, chunks.Count);
        Assert.Equal("line0", chunks[0]);
        Assert.Equal("line199", chunks[^1]);
    }

    private static ResultsWriter CreateWriter(List<string> chunks) =>
        new("q", chunk =>
        {
            if (chunk.Text is { Length: > 0 } text)
            {
                chunks.Add(text);
            }
        });
}
