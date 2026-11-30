namespace LinqCode.Abstractions.Debugging;

/// <summary>
/// 调试相关的用户可见文案。适配器定位器（<c>LinqCode.Debugger</c>）与两个前端共用同一份，
/// 避免同一句话在三个文件里各写一遍后悄悄漂移。
/// <para>
/// 【为什么是属性而不是 const】Windows 与 Linux/macOS 的适配器文件名、安装包名、可执行位
/// 都不同，文案必须跟着平台走；写死成 const 就等于把「下错包」这种错误固化成提示语。
/// </para>
/// </summary>
public static class DebugMessages
{
    /// <summary>netcoredbg 缺失时的可操作提示：先给自动化手段，再给手工路径。</summary>
    public static string NetCoreDbgMissing
    {
        get
        {
            var artifact = NetCoreDbgArtifact.Current;
            if (!artifact.IsSupported)
            {
                // 上游没有该平台的构建。给一条「自己编」的出路，但不假装随包那份能用。
                return $"当前平台（{artifact.RuntimeIdentifier}）没有官方 netcoredbg 构建："
                    + "3.2.0-1092 只发布 win-x64 / linux-x64 / linux-arm64 / osx-arm64。"
                    + "该平台的调试功能不可用；如果自行编译了 netcoredbg，"
                    + "可用环境变量 LINQCODE_NETCOREDBG_PATH 指向自建的 netcoredbg 可执行文件。";
            }

            var fetchCommand = OperatingSystem.IsWindows()
                ? "scripts\\fetch-netcoredbg.ps1"
                : $"pwsh scripts/fetch-netcoredbg.ps1 -Runtime {artifact.RuntimeIdentifier}";
            return "未找到 netcoredbg 调试适配器。请运行 " + fetchCommand + " 自动获取，"
                + $"或把官方 {artifact.ArchiveName} 解压到程序目录的 netcoredbg 子目录"
                + $"（需含 {artifact.AdapterFileName} 与 {artifact.ShimFileName}），"
                + $"或设置环境变量 {NetCoreDbgLocatorEnvironment.PathVariable} 指向 netcoredbg 可执行文件；"
                + "也会自动尝试 VS Code / Trae / Cursor 等编辑器扩展内置的 netcoredbg。";
        }
    }

    /// <summary>
    /// 适配器找到了、也启动了，但无法完成启动握手时的下一步。
    /// 这种失败在 DAP 里只剩一句 <c>Failed command 'configurationDone' : 0x80004005</c>，
    /// 不改写就等于让用户对着十六进制号发呆。
    /// <para>
    /// Windows 上绝对主因是「安装目录含非 ASCII 字符」（netcoredbg 按窄字符解析自身路径）；
    /// Linux/macOS 上路径是 UTF-8，那个坑不存在，主因换成执行位与架构不匹配——
    /// 两个平台各说各的，不共用一段话。
    /// </para>
    /// </summary>
    public static string AdapterStartFailedHint => OperatingSystem.IsWindows()
        ? WindowsAdapterStartFailedHint
        : UnixAdapterStartFailedHint;

    private const string WindowsAdapterStartFailedHint =
        "适配器已找到但未能开始调试（0x80004005 / E_FAIL），这与查询代码无关。最常见的原因是"
        + "netcoredbg 所在目录含非 ASCII 字符（如 G:\\学习demo\\...）：它按窄字符解析自身路径，"
        + "此时连原因都不打印。程序启动前会自动把它镜像到纯 ASCII 目录重试，仍失败时可依次尝试："
        + "1) 手动把 netcoredbg 目录复制到形如 C:\\LinqCode\\netcoredbg 的位置，"
        + "并用 LINQCODE_NETCOREDBG_PATH 指向该处的 netcoredbg.exe；"
        + "2) 设置 LINQCODE_DEBUG_ADAPTER_LOG=<文件路径> 重试，把该文件与完整报错一起反馈；"
        + "3) 换一个 netcoredbg（VS Code / Trae / Cursor 的 C# 扩展自带的 netcoredbg.exe 亦可）。";

    private const string UnixAdapterStartFailedHint =
        "适配器已找到但未能开始调试（0x80004005 / E_FAIL），这与查询代码无关。Linux / macOS 上的常见原因："
        + "1) 适配器或 libdbgshim 缺执行位（chmod +x netcoredbg；noexec 挂载点同样会失败）；"
        + "2) 适配器架构与目标进程不符（例如 x64 适配器去调试 arm64 程序）；"
        + "3) libdbgshim.so / libdbgshim.dylib 与目标运行时版本不匹配。"
        + "程序启动前会读文件头核对平台与架构，放错包会在启动前直接报出该下的包名，不会走到这一步。"
        + "仍失败时可依次尝试：1) 换一份同架构的适配器，用 LINQCODE_NETCOREDBG_PATH 指定；"
        + "2) 设置 LINQCODE_DEBUG_ADAPTER_LOG=<文件路径> 重试，把该文件与完整报错一起反馈。";

    /// <summary>
    /// 适配器只能从含非 ASCII 字符的目录里被发现，又复制不到 ASCII 目录时的说明。
    /// 这不是「没装好」，而是 netcoredbg 自身的路径限制，必须说清是哪个目录、为什么失败。
    /// <para>只会在 Windows 上产生：Linux/macOS 的路径是 UTF-8 字节，没有这个限制。</para>
    /// </summary>
    public static string AdapterRelocationFailed(string source, string reason) =>
        "netcoredbg 位于含非 ASCII 字符的目录，必须复制到纯 ASCII 目录才能启动，但复制失败。"
        + $"{Environment.NewLine}源目录：{source}"
        + $"{Environment.NewLine}原因：{reason}"
        + $"{Environment.NewLine}可手动把 netcoredbg 目录复制到形如 C:\\LinqCode\\netcoredbg 的位置，"
        + "再用环境变量 LINQCODE_NETCOREDBG_PATH 指向该处的 netcoredbg.exe。";

    /// <summary>
    /// 适配器文件存在但没有执行位（Linux/macOS）。
    /// 这种情况进程会以 Permission denied 直接失败，报错里只有「无法启动」，
    /// 必须点名是哪个文件、以及怎么修。
    /// </summary>
    public static string AdapterNotExecutable(string path, string reason) =>
        "netcoredbg 缺少执行位，无法启动（Permission denied）。"
        + $"{Environment.NewLine}路径：{path}"
        + $"{Environment.NewLine}原因：{reason}"
        + $"{Environment.NewLine}可手动执行：chmod +x \"{path}\"；"
        + "若该目录挂在 noexec 分区上，需改到其它目录后再用 LINQCODE_NETCOREDBG_PATH 指定。";

    /// <summary>
    /// 适配器是**另一个平台**的可执行文件：Linux 上放了 <c>netcoredbg.exe</c>，
    /// 或 Windows 上解压了 <c>linux-amd64.tar.gz</c>。这属于「放错了文件」，
    /// 与「没装」是两回事，必须把两边平台都点名，否则用户只会看到 Exec format error。
    /// </summary>
    public static string AdapterWrongPlatform(string path, string detected, string expected) =>
        $"netcoredbg 是 {detected} 平台的可执行文件，当前系统是 {expected}，无法启动。"
        + $"{Environment.NewLine}路径：{path}"
        + $"{Environment.NewLine}{FetchHint()}";

    /// <summary>
    /// 适配器架构与本机不符：arm64 机器放了 x64 包（或反之）。
    /// macOS arm64 上的 Rosetta、Windows x64 上的 WOW64 已在判定里放行，走到这里就是真的跑不了。
    /// </summary>
    public static string AdapterArchitectureMismatch(string path, string fileArchitecture, string hostArchitecture) =>
        $"netcoredbg 的架构与本机不符：文件是 {fileArchitecture}，本机是 {hostArchitecture}，无法启动。"
        + $"{Environment.NewLine}路径：{path}"
        + $"{Environment.NewLine}{FetchHint()}";

    /// <summary>「该去下哪个包」的唯一说法：两条诊断文案共用，免得一处改了一处忘。</summary>
    private static string FetchHint()
    {
        var artifact = NetCoreDbgArtifact.Current;
        if (!artifact.IsSupported)
        {
            return "上游没有该平台的官方构建；如已自行编译，用环境变量 "
                + $"{NetCoreDbgLocatorEnvironment.PathVariable} 指向自建的可执行文件。";
        }

        return OperatingSystem.IsWindows()
            ? $"请运行 scripts\\fetch-netcoredbg.ps1 获取本平台产物（官方 {artifact.ArchiveName}）。"
            : $"请运行 pwsh scripts/fetch-netcoredbg.ps1 -Runtime {artifact.RuntimeIdentifier}"
              + $"（官方 {artifact.ArchiveName}）。";
    }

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

/// <summary>
/// 环境变量名的单一真相。文案里要引用它们，但定位器在 <c>LinqCode.Debugger</c>，
/// 文案在 <c>LinqCode.Abstractions</c>——Abstractions 不能反过来引用上层，所以常量放这里，
/// 定位器再用自己的 <c>EnvironmentVariable</c> 别名暴露同一个值（有测试钉住两者一致）。
/// </summary>
public static class NetCoreDbgLocatorEnvironment
{
    /// <summary>显式指定适配器路径（文件或目录）。</summary>
    public const string PathVariable = "LINQCODE_NETCOREDBG_PATH";

    /// <summary>让适配器以 <c>--log=&lt;路径&gt;</c> 启动，写下它自己的时序。</summary>
    public const string LogVariable = "LINQCODE_DEBUG_ADAPTER_LOG";
}
