using LinqCode.Runtime.Results;

namespace LINQPad;

public static partial class Util
{
    // 容错执行：把「可能抛」的表达式包成有默认值的表达式，脚本里不用到处 try/catch。
    /// <summary>执行一个取值函数；抛异常时返回 <paramref name="valueIfError"/>。</summary>
    /// <param name="func">要执行的取值函数。</param>
    /// <param name="valueIfError">出错时的返回值。</param>
    /// <param name="dumpException">
    /// 出错时是否把异常对象输出到结果区。默认 <see langword="false"/> ——
    /// 用 <c>Util.Try</c> 的场合通常「出错是可预期的」，默认刷一堆红字反而盖住真正的输出。
    /// </param>
    public static T Try<T>(Func<T> func, T valueIfError, bool dumpException = false)
    {
        ArgumentNullException.ThrowIfNull(func);

        try
        {
            return func();
        }
        catch (Exception ex)
        {
            ReportIfNeeded(ex, dumpException);
            return valueIfError;
        }
    }

    /// <summary>执行一个取值函数；抛异常时返回 <paramref name="valueIfError"/> 算出的值。</summary>
    /// <remarks>
    /// 拿到异常本身（而不是固定默认值）才能「按异常类型给不同兜底」：
    /// <c>Util.Try(() =&gt; ReadConfig(), ex =&gt; ex is FileNotFoundException ? 默认值 : 抛出思路…)</c>。
    /// </remarks>
    public static T Try<T>(Func<T> func, Func<Exception, T> valueIfError, bool dumpException = false)
    {
        ArgumentNullException.ThrowIfNull(func);
        ArgumentNullException.ThrowIfNull(valueIfError);

        try
        {
            return func();
        }
        catch (Exception ex)
        {
            ReportIfNeeded(ex, dumpException);
            return valueIfError(ex);
        }
    }

    /// <summary>执行一个动作；返回抛出的异常（没抛就返回 <see langword="null"/>）。</summary>
    /// <remarks>
    /// 返回值是「异常对象」而不是 <see langword="bool"/>：脚本里接着写
    /// <c>Util.Try(() =&gt; 危险操作())?.Message.Dump()</c> 就能定位原因，
    /// 而 <see langword="bool"/> 只能告诉你「失败了」，还得再猜为什么。
    /// </remarks>
    public static Exception? Try(Action action, bool dumpException = false)
    {
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            action();
            return null;
        }
        catch (Exception ex)
        {
            ReportIfNeeded(ex, dumpException);
            return ex;
        }
    }

    /// <summary>按需把异常输出到结果区。</summary>
    private static void ReportIfNeeded(Exception exception, bool dumpException)
    {
        if (dumpException)
        {
            ResultsWriter.Current?.WriteObject(exception, "Util.Try 捕获的异常");
        }
    }
}
