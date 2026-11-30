using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

public static partial class UpdateStartupGuard
{
    // 子进程结局：就绪 / 提前退出 / 超时。
    private enum ChildStatus
    {
        Ready,
        ExitedCleanly,
        Crashed,
        TimedOut,
    }
}
