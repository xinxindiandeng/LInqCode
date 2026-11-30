using System.Runtime.CompilerServices;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

/// <summary>仅供 <see cref="DumpExtensions.Dump{T}(T, string?, AutoTitleTag)"/> 与标题重载消歧的空标记类型。</summary>
public readonly struct AutoTitleTag;

/// <summary>脚本内可用的 Dump API。写入当前执行会话的结果流。</summary>
public static class DumpExtensions
{
    /// <summary>
    /// 输出对象；未给标题时按「自动生成表头」开关决定是否用调用表达式的源码文本当标题。
    /// </summary>
    /// <remarks>
    /// 末尾的标记参数只用于重载消歧：<c>value.Dump("标题")</c> 的前两个参数与标题重载同型，
    /// 只有多一个带默认值的参数，编译器才会优先选中显式标题重载，而不是把 "标题" 当表达式文本。
    /// </remarks>
    /// <remarks>
    /// 行号由编译器按 <c>#line</c> 映射回查询文件，所以这里拿到的就是编辑器里的行号，
    /// 「从编辑器滚动结果」直接用它定位块。
    /// </remarks>
    public static T Dump<T>(
        this T value,
        [CallerArgumentExpression("value")] string? expression = null,
        AutoTitleTag autoTitle = default,
        [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteObject(
            value,
            ResultDisplayOptions.GenerateHeadings ? expression : null,
            sourceLine: SourceLine(sourceLine));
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
        ResultsWriter.Current?.WriteObject(value, toGrid: toGrid);
        return value;
    }

    public static T Dump<T>(this T value, string? title, bool toGrid)
    {
        ResultsWriter.Current?.WriteObject(value, title, toGrid: toGrid);
        return value;
    }

    /// <summary>按调用表达式自动生成标题。</summary>
    public static T DumpTell<T>(
        this T value,
        [CallerArgumentExpression("value")] string? expression = null,
        [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteObject(value, expression, sourceLine: SourceLine(sourceLine));
        return value;
    }

    public static ReadOnlySpan<char> Dump(
        this ReadOnlySpan<char> value,
        string? title = null,
        [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteText(value.ToString(), title, SourceLine(sourceLine));
        return value;
    }

    public static ReadOnlySpan<byte> Dump(this ReadOnlySpan<byte> value, string? title = null)
    {
        ResultsWriter.Current?.WriteObject(value.ToArray(), title);
        return value;
    }

    /// <summary>把文本作为独立片段输出，不做对象图展开。</summary>
    public static string DumpText(this string value, string? title = null, [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteText(value, title, SourceLine(sourceLine));
        return value;
    }

    public static void DumpAll<T>(
        this IEnumerable<T> source,
        string? title = null,
        [CallerLineNumber] int sourceLine = 0) =>
        ResultsWriter.Current?.WriteObject(source, title, sourceLine: SourceLine(sourceLine));

    /// <summary>编译器给不出行号时按 0 返回，这里统一换成「未知」。</summary>
    private static int? SourceLine(int line) => line > 0 ? line : null;
}
