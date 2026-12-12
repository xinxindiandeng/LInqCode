namespace LinqCode.Runtime.Script;

/// <summary>
/// 当前查询的命令行参数（脚本侧的 <c>Util.CommandLineArgs</c> 就是它）。
/// </summary>
/// <remarks>
/// <para>
/// 【为什么不是 <c>Environment.GetCommandLineArgs()</c>】那是宿主进程的命令行：
/// 里面是 <c>lprun.exe script.linq a b</c>。脚本要的是「a b」这一段，
/// 两者的差别不只是开头多几个词 —— 宿主可能被界面启动、也可能带着自己的诊断开关。
/// </para>
/// <para>
/// 【为什么是 AsyncLocal】查询可以并发（多个页签各跑一个），而参数属于「这一条查询」。
/// 静态可变字段在并发下会互相覆盖；<c>AsyncLocal</c> 随执行上下文流动，
/// <c>QueryExecutor</c> 起跑时写入、结束时复位，天然隔离。
/// </para>
/// </remarks>
internal static class ScriptArguments
{
    private static readonly AsyncLocal<string[]?> Ambient = new();

    /// <summary>当前查询的参数；不在查询中时是空数组（不是 <see langword="null"/>）。</summary>
    public static string[] Current
    {
        get => Ambient.Value ?? [];
        set => Ambient.Value = value;
    }
}
