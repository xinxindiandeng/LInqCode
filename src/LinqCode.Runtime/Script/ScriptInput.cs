namespace LinqCode.Runtime.Script;

/// <summary>
/// 脚本交互输入（<c>Util.ReadLine</c>）的宿主能力声明。
/// </summary>
/// <remarks>
/// <para>
/// 【为什么需要显式声明】<c>ReadLine</c> 有两种实现：结果区里的输入框（WPF，靠事件回传），
/// 与控制台读一行（CLI）。判据不能是「有没有 <c>Console</c>」—— 测试进程、GUI 进程
/// 也有 <c>Console</c> 对象，但读它会挂住或立刻得到空串，而这两种都不是用户期望的行为。
/// 由宿主在启动时声明「我这里能读控制台」，是唯一不会猜错的信号。
/// </para>
/// <para>
/// 【默认 false】Arc 与 WPF 都不声明；<c>LinqCode.Cli</c> 在入口处打开。
/// 未声明时 <c>ReadLine</c> 返回空串，行为与修复前一致（不挂起、不抛）。
/// </para>
/// </remarks>
public static class ScriptInput
{
    /// <summary>当前宿主是否支持从标准输入读一行。</summary>
    public static bool ConsoleAvailable { get; set; }
}
