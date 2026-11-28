using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
    /// <summary>
    /// 临时断点：启动时用来「先停在用户代码第一行」，运行期用来「运行到光标」。
    /// 它只在适配器里存在一瞬——第一次停下后由 <see cref="RemoveTransientBreakpointAsync"/> 撤掉，
    /// 否则循环里的同一行会被反复命中，调试器就变成了「永远停在这一行」。
    /// </summary>
    private IReadOnlyList<BreakpointSpec> WithTransientBreakpoint(int? runToLine, IReadOnlyList<BreakpointSpec> user)
    {
        if (runToLine is not { } line || line < 1 || user.Any(item => item.Line == line))
        {
            return user;
        }

        _transientLine = line;
        Interlocked.Exchange(ref _transientArmed, 1);
        return user.Append(new BreakpointSpec(line)).ToArray();
    }

    /// <summary>
    /// 串行链原语：等前一次下发结束（失败也无所谓）再执行这一次，保证适配器里最后一次落地的是最新集合。
    /// </summary>
    private static async Task RunAfterAsync(Task previous, Task current)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception)
        {
        }

        await current.ConfigureAwait(false);
    }

    private async Task RemoveTransientBreakpointAsync()
    {
        try
        {
            await SendBreakpointsAsync(_userBreakpoints, _userBreakpoints.Count, _cts.Token).ConfigureAwait(false);
        }
        catch (DebugSessionException)
        {
        }
        catch (OperationCanceledException)
        {
        }
    }
}
