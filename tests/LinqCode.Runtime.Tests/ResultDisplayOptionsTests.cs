using LINQPad;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>「视图」菜单的两个结果展示开关：数据网格与自动表头。</summary>
/// <remarks>
/// 开关是静态状态，必须读回默认值，否则测试之间互相污染（同一个进程里跑全部用例）。
/// </remarks>
public sealed class ResultDisplayOptionsTests
{
    private sealed class Customer
    {
        public int Id { get; init; } = 7;
    }

    [Fact]
    public void GridToggleAndAutoHeadingsApplyToDump()
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("q", chunks.Add);
        var previous = ResultsWriter.Current;
        ResultsWriter.Current = writer;
        ResultDisplayOptions.ToGrid = true;
        ResultDisplayOptions.GenerateHeadings = true;
        try
        {
            var customer = new Customer();
            customer.Dump();          // 标题取调用表达式 "customer"，渲染成一行横表
            customer.Dump(false);     // 显式参数优先：仍渲染竖表
        }
        finally
        {
            ResultsWriter.Current = previous;
            ResultDisplayOptions.ToGrid = false;
            ResultDisplayOptions.GenerateHeadings = false;
        }

        Assert.Equal(2, chunks.Count);
        Assert.Equal("customer", chunks[0].Title);
        // 横表：成员名当表头；竖表的表头是「类型名 + Value」，两者可区分。
        Assert.Contains("<th>Id</th>", chunks[0].Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<th>Value</th>", chunks[0].Html, StringComparison.Ordinal);
        Assert.Contains("<th>Value</th>", chunks[1].Html, StringComparison.Ordinal);
    }
}
