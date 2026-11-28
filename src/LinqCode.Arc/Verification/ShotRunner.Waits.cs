using System.Diagnostics;
using System.IO;
using Avalonia.Headless;
using Avalonia.Threading;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{

    /// <summary>
    /// 在界面线程上把一条异步动作泵到完成：调试启动/停止要改控件集合，
    /// 丢到线程池上跑会撞 <c>VerifyAccess</c>。
    /// </summary>
    private static void RunPumped(Func<Task> action)
    {
        var task = action();
        var stopwatch = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (stopwatch.ElapsedMilliseconds > 30000)
            {
                throw new TimeoutException("异步动作在 30 秒内没有完成。");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        task.GetAwaiter().GetResult();
    }


    /// <summary>
    /// 等适配器输出里出现某段文字。
    /// </summary>
    /// <remarks>
    /// 不能「FlushOutput 之后立刻读」：异常中断时状态文案先到，异常详情（补问 exceptionInfo）
    /// 与输出区写入都要晚一步。之前这条断言偶发失败过一次，就是踩在这里。
    /// </remarks>
    private static bool WaitForDebugOutput(ArcDocument document, string needle, int timeoutMs = 3000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            document.Debug.FlushOutput();
            if (document.Debug.OutputText.Contains(needle, StringComparison.Ordinal))
            {
                return true;
            }

            if (stopwatch.ElapsedMilliseconds >= timeoutMs)
            {
                return false;
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }
    }


    /// <summary>
    /// 等状态栏变成指定文案。用于区分「异常停下」与「断点停下」——
    /// 两者的 <see cref="ArcDocument.IsDebugging"/> / ExecutionLine 形态完全一样。
    /// </summary>
    private static bool WaitForDebugStateText(ArcDocument document, string expected, int timeoutMs = 8000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            Dispatcher.UIThread.RunJobs();
            if (string.Equals(document.Debug.StateText, expected, StringComparison.Ordinal))
            {
                break;
            }

            if (!document.Debug.IsActive)
            {
                break;
            }

            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
        return string.Equals(document.Debug.StateText, expected, StringComparison.Ordinal);
    }


    /// <summary>等 DAP 的 stopped 事件：调用栈/变量要等它回来才非空。</summary>
    private static void WaitForDebugPause(ArcDocument document)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!document.Debug.IsPaused && document.Debug.IsActive && stopwatch.ElapsedMilliseconds < 5000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
    }


    /// <summary>
    /// 等执行行落到目标行。运行到光标是异步的：命令返回时执行行还是上一次停下的那一份，
    /// 只看 <c>IsPaused</c> 会把旧状态当成功。
    /// </summary>
    private static bool WaitForDebugLine(ArcDocument document, int line, int timeoutMs = 8000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            Dispatcher.UIThread.RunJobs();
            if (document.Debug.ExecutionLine == line || (!document.Debug.IsPaused && !document.Debug.IsActive))
            {
                break;
            }

            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
        return document.Debug.ExecutionLine == line;
    }


    /// <summary>短时间泵消息：单步命令是异步的，等它把新的 stopped 事件投递回来。</summary>
    private static void PumpDebug(int milliseconds)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < milliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }
    }

    /// <summary>泵三帧：布局与自绘都要等两帧才稳定。</summary>
    private static void PumpFrames()
    {
        for (var frame = 0; frame < 3; frame++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }
    }

    /// <summary>等连接树的子节点加载完（懒加载走后台任务）。</summary>
    private static void WaitForSchemaChildren(ArcSchemaNode node)
    {
        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 5000 && node.Children.Count == 0)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
