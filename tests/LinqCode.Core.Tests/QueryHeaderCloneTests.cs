using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 头部复制的契约：执行选中要临时改种类，改的是副本而不是用户脚本本身。
/// </summary>
public sealed class QueryHeaderCloneTests
{
    [Fact]
    public void CloneDoesNotShareMutableState()
    {
        var original = new QueryHeader { Name = "Query1" };
        original.SetKind(QueryKind.Program);
        original.References.Add("/r:a.dll");
        original.NuGetReferences.Add(new NuGetReference("Newtonsoft.Json", "13.0.3"));

        var clone = original.Clone();
        clone.SetKind(QueryKind.Statements);
        clone.References.Add("/r:b.dll");
        clone.NuGetReferences[0] = new NuGetReference("Newtonsoft.Json", "12.0.1");

        Assert.Equal(QueryKind.Program, original.Kind);
        Assert.Single(original.References);
        Assert.Equal("13.0.3", original.NuGetReferences[0].Version);
        Assert.Equal("Query1", clone.Name);
        Assert.Equal(2, clone.References.Count);
    }

    [Fact]
    public void CloneKeepsConnectionByReference()
    {
        // 连接按引用共享：复制会让"改连接"在两个副本之间失联。
        var header = new QueryHeader { Connection = new ConnectionHeader { Id = "Sample", DriverName = "SQLite" } };
        var clone = header.Clone();

        Assert.Same(header.Connection, clone.Connection);
    }
}
