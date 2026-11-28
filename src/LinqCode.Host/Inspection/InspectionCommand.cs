using System.Text.Json;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Host.Inspection;

/// <summary><c>--inspect</c> 模式：stdin 读取 JSON 请求，stdout 写出反汇编结果。</summary>
internal static class InspectionCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<int> RunAsync()
    {
        NativeInspectionRequest? request;
        try
        {
            request = await JsonSerializer
                .DeserializeAsync<NativeInspectionRequest>(Console.OpenStandardInput(), JsonOptions)
                .ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            await Console.Error.WriteLineAsync($"检查请求格式无效：{ex.Message}").ConfigureAwait(false);
            return 2;
        }

        if (request is null)
        {
            await Console.Error.WriteLineAsync("缺少检查请求。").ConfigureAwait(false);
            return 2;
        }

        var result = NativeInspector.Inspect(request);
        await JsonSerializer
            .SerializeAsync(Console.OpenStandardOutput(), result, JsonOptions)
            .ConfigureAwait(false);
        await Console.Out.FlushAsync().ConfigureAwait(false);
        return 0;
    }
}
