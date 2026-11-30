using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Arc.Services.Documents;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 可变槽位（<c>DumpContainer</c>）在 Arc 结果区的落地：同一槽只留最后一块，位置不变。
/// </summary>
/// <remarks>
/// 离屏截图（<c>--shot</c>）用的是内置演示脚本，里面没有 <c>DumpContainer</c>，
/// 覆盖不到这条路径；而「替换」如果只在 WPF 端做对，Arc 端就会堆出一长串历史值，
/// 两端行为分叉又恰好是截图看不见的那一类。
/// </remarks>
public sealed class ArcDumpContainerTests
{
    [Fact]
    public async Task SameSlotReplacesTheEarlierBlockInPlace()
    {
        var document = Create();

        document.Accept(Chunk("dc-1", "<div>旧值</div>", sequence: 1));
        document.Accept(Chunk(null, "<div>中间块</div>", sequence: 2));
        document.Accept(Chunk("dc-1", "<div>新值</div>", sequence: 3));
        await document.DrainPendingChunksAsync();

        // 槽位块 + 中间块 = 2；槽位的两次输出不能各占一份。
        Assert.Equal(2, document.RawHtml.Count);
        Assert.Contains("新值", document.RawHtml[0], StringComparison.Ordinal);
        Assert.Contains("中间块", document.RawHtml[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplacingASlotKeepsTheResultCountStable()
    {
        var document = Create();
        document.Accept(Chunk("dc-2", "<div>第一次</div>", sequence: 1));
        await document.DrainPendingChunksAsync();
        var before = document.Results.Count;

        document.Accept(Chunk("dc-2", "<div>第二次</div>", sequence: 2));
        await document.DrainPendingChunksAsync();

        Assert.Equal(before, document.Results.Count);
    }

    [Fact]
    public async Task OrdinaryChunksStillAppend()
    {
        var document = Create();
        document.Accept(Chunk(null, "<div>一</div>", sequence: 1));
        document.Accept(Chunk(null, "<div>二</div>", sequence: 2));
        await document.DrainPendingChunksAsync();

        Assert.Equal(2, document.RawHtml.Count);
    }

    private static ResultChunk Chunk(string? slot, string html, long sequence) =>
        new("q-slot", sequence, ResultPayloadKind.Html, null, null, html, null, DateTimeOffset.Now, Slot: slot);

    private static ArcDocument Create() =>
        new(
            new StubCompiler(QueryDoubles.Success("ok")),
            new StubSessionFactory(_ => Task.CompletedTask),
            QueryDoubles.Options,
            // 测试里没有消息循环，回写直接在当前线程执行。
            post: action => action());
}
