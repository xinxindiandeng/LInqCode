using System.Runtime.CompilerServices;

namespace Lp.Runtime.Results;

/// <summary>脚本内可用的 Dump API。写入当前执行会话的结果流。</summary>
public static class DumpExtensions
{
    public static T Dump<T>(this T value)
    {
        ResultsWriter.Current?.WriteObject(value);
        return value;
    }

    public static T Dump<T>(this T value, string? title)
    {
        ResultsWriter.Current?.WriteObject(value, title);
        return value;
    }

    public static T Dump<T>(this T value, int depth)
    {
        ResultsWriter.Current?.WriteObject(value, maxDepth: depth);
        return value;
    }

    public static T Dump<T>(this T value, string? title, int depth)
    {
        ResultsWriter.Current?.WriteObject(value, title, depth);
        return value;
    }

    public static T Dump<T>(this T value, bool toGrid)
    {
        ResultsWriter.Current?.WriteObject(value);
        return value;
    }

    public static T Dump<T>(this T value, string? title, bool toGrid)
    {
        ResultsWriter.Current?.WriteObject(value, title);
        return value;
    }

    /// <summary>按调用表达式自动生成标题。</summary>
    public static T DumpTell<T>(this T value, [CallerArgumentExpression("value")] string? expression = null)
    {
        ResultsWriter.Current?.WriteObject(value, expression);
        return value;
    }

    public static ReadOnlySpan<char> Dump(this ReadOnlySpan<char> value, string? title = null)
    {
        ResultsWriter.Current?.WriteText(value.ToString(), title);
        return value;
    }

    public static ReadOnlySpan<byte> Dump(this ReadOnlySpan<byte> value, string? title = null)
    {
        ResultsWriter.Current?.WriteObject(value.ToArray(), title);
        return value;
    }

    /// <summary>把文本作为独立片段输出，不做对象图展开。</summary>
    public static string DumpText(this string value, string? title = null)
    {
        ResultsWriter.Current?.WriteText(value, title);
        return value;
    }

    public static void DumpAll<T>(this IEnumerable<T> source, string? title = null) =>
        ResultsWriter.Current?.WriteObject(source, title);
}
