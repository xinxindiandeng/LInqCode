namespace LinqCode.Runtime.Results;

/// <summary>
/// 脚本入口的表达式输出：等待 Task/ValueTask 后再写入结果流。
/// </summary>
/// <remarks>
/// 脚本编译的入口返回值会丢失，所以表达式模式必须在代码内输出。
/// 普通 <c>Dump()</c> 会把 <see cref="ValueTask{TResult}"/> 当成结构体打印，
/// 这里先等待完成再输出，保持与手工包装器 <c>AwaitIfNeededAsync</c> 一致。
/// 非泛型 Task/ValueTask 没有结果值，只等待完成、不写结果块。
/// </remarks>
public static class ScriptDump
{
    public static Task WriteAsync(object? value)
    {
        ResultsWriter.Current?.WriteObject(value);
        return Task.CompletedTask;
    }

    public static async Task WriteAsync<T>(Task<T> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ResultsWriter.Current?.WriteObject(await value.ConfigureAwait(false));
    }

    public static async Task WriteAsync(Task value)
    {
        // 表达式恰好是 null 字面量时会绑定到本重载（两个重载都适用，Task 更具体）：
        // 此时要的是「值就是 null」，不是「传了个空 Task」。
        if (value is null)
        {
            ResultsWriter.Current?.WriteObject(null);
            return;
        }

        await value.ConfigureAwait(false);
    }

    public static async Task WriteAsync<T>(ValueTask<T> value)
    {
        ResultsWriter.Current?.WriteObject(await value.ConfigureAwait(false));
    }

    public static async Task WriteAsync(ValueTask value) =>
        await value.ConfigureAwait(false);

    public static Task WriteAsync<T>(T value)
    {
        ResultsWriter.Current?.WriteObject(value);
        return Task.CompletedTask;
    }
}
