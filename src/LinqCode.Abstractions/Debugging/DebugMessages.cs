namespace LinqCode.Abstractions.Debugging;

/// <summary>
/// 调试相关的用户可见文案。适配器定位器（<c>LinqCode.Debugger</c>）与两个前端共用同一份，
/// 避免同一句话在三个文件里各写一遍后悄悄漂移。
/// </summary>
public static class DebugMessages
{
    /// <summary>netcoredbg 缺失时的可操作提示：先给自动化手段，再给手工路径。</summary>
    public const string NetCoreDbgMissing =
        "未找到 netcoredbg 调试适配器。请运行 scripts\\fetch-netcoredbg.ps1 自动获取，"
        + "或把官方 netcoredbg-win64.zip 解压到程序目录的 netcoredbg 子目录（需含 netcoredbg.exe 与 dbgshim.dll），"
        + "或设置环境变量 LINQCODE_NETCOREDBG_PATH 指向 netcoredbg 可执行文件；"
        + "也会自动尝试 VS Code / Trae / Cursor 等编辑器扩展内置的 netcoredbg。";

    /// <summary>
    /// 适配器找到了、也启动了，但无法完成启动握手时的下一步。
    /// 这种失败在 DAP 里只剩一句 <c>Failed command 'configurationDone' : 0x80004005</c>，
    /// 不改写就等于让用户对着十六进制号发呆。
    /// </summary>
    public const string AdapterStartFailedHint =
        "适配器已找到但未能开始调试（0x80004005 / E_FAIL），这与查询代码无关。最常见的原因是"
        + "netcoredbg 所在目录含非 ASCII 字符（如 G:\\学习demo\\...）：它按窄字符解析自身路径，"
        + "此时连原因都不打印。程序启动前会自动把它镜像到纯 ASCII 目录重试，仍失败时可依次尝试："
        + "1) 手动把 netcoredbg 目录复制到形如 C:\\LinqCode\\netcoredbg 的位置，"
        + "并用 LINQCODE_NETCOREDBG_PATH 指向该处的 netcoredbg.exe；"
        + "2) 设置 LINQCODE_DEBUG_ADAPTER_LOG=<文件路径> 重试，把该文件与完整报错一起反馈；"
        + "3) 换一个 netcoredbg（VS Code / Trae / Cursor 的 C# 扩展自带的 netcoredbg.exe 亦可）。";

    /// <summary>
    /// 适配器只能从含非 ASCII 字符的目录里被发现，又复制不到 ASCII 目录时的说明。
    /// 这不是「没装好」，而是 netcoredbg 自身的路径限制，必须说清是哪个目录、为什么失败。
    /// </summary>
    public static string AdapterRelocationFailed(string source, string reason) =>
        "netcoredbg 位于含非 ASCII 字符的目录，必须复制到纯 ASCII 目录才能启动，但复制失败。"
        + $"{Environment.NewLine}源目录：{source}"
        + $"{Environment.NewLine}原因：{reason}"
        + $"{Environment.NewLine}可手动把 netcoredbg 目录复制到形如 C:\\LinqCode\\netcoredbg 的位置，"
        + "再用环境变量 LINQCODE_NETCOREDBG_PATH 指向该处的 netcoredbg.exe。";

    /// <summary>
    /// 「设置下一语句」在适配器不支持时的说明。
    /// <para>
    /// 这里必须把「不支持」和「替代方案的真实语义」都说清：运行到光标也能把执行推进到目标行，
    /// 但它会**真的执行**中间代码，与「跳过中间代码」不是一回事——不说清，用户会以为循环被跳过了。
    /// </para>
    /// </summary>
    public const string SetNextStatementUnsupported =
        "当前调试引擎不支持「设置下一语句」：它没有实现 DAP 的 gotoTargets / goto，"
        + "netcoredbg 对这两个请求一律返回 0x80004001（E_NOTIMPL），无法移动指令指针。"
        + "可改用「运行到光标」（Ctrl+F10）——注意它会从当前位置一路执行到目标行，中间代码会真的运行。";
}
