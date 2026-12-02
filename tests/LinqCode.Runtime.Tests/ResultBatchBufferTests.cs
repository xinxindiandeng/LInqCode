using LinqCode.Abstractions.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class ResultBatchBufferTests
{
    [Fact]
    public void AddSignalsFlushWhenCountReached()
    {
        var buffer = new ResultBatchBuffer(maxCount: 3, maxBytes: long.MaxValue);

        Assert.False(buffer.Add(Chunk(0)));
        Assert.False(buffer.Add(Chunk(1)));
        Assert.True(buffer.Add(Chunk(2)));

        var batch = buffer.Drain();
        Assert.Equal(3, batch.Count);
        Assert.Equal(0, buffer.Count);
    }

    [Fact]
    public void AddSignalsFlushWhenBytesReached()
    {
        var buffer = new ResultBatchBuffer(maxCount: 100, maxBytes: 100);

        // 单块 200 字符已超过一批的字节上限：应立即要求发送，且不丢块。
        Assert.True(buffer.Add(Chunk(0, textLength: 200)));
        Assert.Single(buffer.Drain());
    }

    [Fact]
    public void DrainEmptiesBufferSoNextBatchStartsFresh()
    {
        var buffer = new ResultBatchBuffer(maxCount: 10, maxBytes: long.MaxValue);
        buffer.Add(Chunk(0));
        buffer.Add(Chunk(1));
        Assert.Equal(2, buffer.Drain().Count);

        Assert.Empty(buffer.Drain());
        buffer.Add(Chunk(2));
        Assert.Single(buffer.Drain());
    }

    private static ResultChunk Chunk(long sequence, int textLength = 0) =>
        new(
            "q",
            sequence,
            ResultPayloadKind.Text,
            null,
            new string('x', textLength),
            null,
            null,
            DateTimeOffset.UnixEpoch);
}
