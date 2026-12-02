using System.Text.Json;
using LinqCode.Abstractions.Results;
using LinqCode.Protocol;
using LinqCode.Protocol.Messages;
using LinqCode.Protocol.Rpc;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public void ExecuteRequestRoundTripsWithConnectionFields()
    {
        var options = RpcConnection.CreateJsonOptions();
        var request = new ExecuteQueryRequest(
            "q1",
            @"C:\cache\q1.dll",
            @"C:\cache\q1.pdb",
            "LpGenerated.QueryRunner",
            "Run",
            false,
            true,
            "Sample",
            [],
            "lp.efcore.sqlite",
            "Data Source=sample.db",
            null);

        var json = JsonSerializer.Serialize(request, options);
        var restored = JsonSerializer.Deserialize<ExecuteQueryRequest>(json, options);

        Assert.NotNull(restored);
        Assert.Equal("Sample", restored.ConnectionName);
        Assert.Equal("lp.efcore.sqlite", restored.DriverId);
        Assert.Equal("Data Source=sample.db", restored.ConnectionString);
        Assert.Equal("Run", restored.EntryMethodName);
    }

    [Fact]
    public void ResultChunkGridPayloadRoundTrips()
    {
        var options = RpcConnection.CreateJsonOptions();
        var chunk = new ResultChunk(
            "q1",
            1,
            ResultPayloadKind.Grid,
            "Result 1",
            "Id\tName",
            null,
            null,
            DateTimeOffset.UnixEpoch,
            new GridPayload(["Id", "Name"], [["1", "Ada"]], 1));

        var json = JsonSerializer.Serialize(chunk, options);
        var restored = JsonSerializer.Deserialize<ResultChunk>(json, options);

        Assert.NotNull(restored);
        Assert.Equal(ResultPayloadKind.Grid, restored.Kind);
        Assert.NotNull(restored.Grid);
        Assert.Equal(new[] { "Id", "Name" }, restored.Grid.Columns);
        Assert.Equal("Ada", restored.Grid.Rows[0][1]);
        Assert.Equal(1, restored.Grid.TotalRows);
    }

    [Fact]
    public void RequestCarriesRuntimeReferencePathsAndLimits()
    {
        var options = RpcConnection.CreateJsonOptions();
        var request = new ExecuteQueryRequest(
            "q1",
            @"C:\cache\q1.dll",
            null,
            null,
            null,
            false,
            true,
            null,
            [],
            ReferencePaths: [@"C:\ext\ExternalProbe.dll"],
            MaxStringLength: 1234,
            MaxChunks: 42);

        var restored = JsonSerializer.Deserialize<ExecuteQueryRequest>(
            JsonSerializer.Serialize(request, options),
            options);

        Assert.NotNull(restored);
        Assert.Equal([@"C:\ext\ExternalProbe.dll"], restored.ReferencePaths);
        Assert.Equal(1234, restored.MaxStringLength);
        Assert.Equal(42, restored.MaxChunks);
    }

    [Fact]
    public void JsonEncodingKeepsChineseReadable()
    {
        var options = RpcConnection.CreateJsonOptions();
        var chunk = new ResultChunk(
            "q1",
            1,
            ResultPayloadKind.Text,
            "标题",
            "中文输出",
            null,
            null,
            DateTimeOffset.UnixEpoch);

        var json = JsonSerializer.Serialize(chunk, options);

        Assert.Contains("中文输出", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u4e2d", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HelloRequestCarriesPipeToken()
    {
        var options = RpcConnection.CreateJsonOptions();
        var request = new HelloRequest(
            ProtocolConstants.CurrentVersion,
            "0.1.0",
            Array.Empty<string>(),
            "a1b2c3");

        var restored = JsonSerializer.Deserialize<HelloRequest>(
            JsonSerializer.Serialize(request, options),
            options);

        Assert.NotNull(restored);
        Assert.Equal("a1b2c3", restored.Token);
    }

    [Fact]
    public void HelloResponseSerializesRejectionReason()
    {
        var options = RpcConnection.CreateJsonOptions();
        var response = new HelloResponse(ProtocolConstants.CurrentVersion + 1, false, "版本不匹配", "0.1.0");

        var restored = JsonSerializer.Deserialize<HelloResponse>(
            JsonSerializer.Serialize(response, options),
            options);

        Assert.NotNull(restored);
        Assert.False(restored.Accepted);
        Assert.Equal("版本不匹配", restored.Reason);
    }
}
