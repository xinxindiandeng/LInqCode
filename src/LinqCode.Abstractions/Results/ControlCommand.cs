namespace LinqCode.Abstractions.Results;

/// <summary>
/// 脚本 → 结果区的命令种类（事件回传的反方向）。
/// </summary>
/// <remarks>
/// 【为什么是语义而不是 JS 片段】命令从脚本发出、跨进程到达宿主、最后落在 WebView 上。
/// 如果脚本侧直接拼 JS，那么「哪个元素、要不要转义、参数怎么编码」这三件事就散落在脚本线程里，
/// 而真正懂 DOM 的只有结果区那一端。这里只表达意图（聚焦 / 求值 / 调方法），
/// 由结果区翻译成 JS —— 翻译逻辑只有一份，将来接 Avalonia 自绘也只需换一个翻译器。
/// <para>
/// 【为什么不用字符串】与 <see cref="ControlEventKind"/> 同理：跨进程要序列化，
/// 枚举在两端只有一份定义；拼错字符串的表现是「命令静默不执行」，不报错。
/// </para>
/// </remarks>
public enum ControlCommandKind
{
    /// <summary>把焦点移到某个元素（<c>Control.Focus()</c>）。</summary>
    Focus,

    /// <summary>全选元素内的文本（<c>TextBox.SelectAll()</c>）。</summary>
    SelectAll,

    /// <summary>求值一段表达式并取回结果（<c>HtmlElement.Eval</c>）。</summary>
    Eval,

    /// <summary>执行一段语句，不等结果（<c>HtmlElement.Run</c>）。</summary>
    Run,

    /// <summary>在元素上调用一个方法（<c>HtmlElement.InvokeMethod</c>）。</summary>
    InvokeMethod,

    /// <summary>把元素内容复制到剪贴板（<c>HtmlElement.CopyClipboard</c>）。</summary>
    Copy,

    /// <summary>清空结果区（<c>Util.ClearResults()</c>）。</summary>
    ClearResults,
}

/// <summary>
/// 一条从脚本发往结果区的命令。
/// </summary>
/// <remarks>
/// 【<see cref="ControlId"/> 为什么可空】聚焦、求值都要指向一个具体元素，
/// 而 <see cref="ControlCommandKind.ClearResults"/> 作用于整个结果区 ——
/// 给它编一个假 id 会让结果区多一条「找不到元素」的分支。
/// <para>
/// 【<see cref="Args"/> 为什么是字符串数组】它们来自 <c>params object[]</c>，
/// 而 object 里的东西（匿名类型、DateTime、枚举）跨进程序列化要靠脚本侧先转成 JSON 文本。
/// 到这里只剩「已经编码好的参数」，结果区按 JSON 字面量拼进 JS，不再解释类型。
/// </para>
/// </remarks>
/// <param name="Kind">命令种类。</param>
/// <param name="ControlId">目标元素的 DOM id；作用于整个结果区时为 <see langword="null"/>。</param>
/// <param name="Code">JS 表达式或语句（<see cref="ControlCommandKind.Eval"/> / <see cref="ControlCommandKind.Run"/>）。</param>
/// <param name="Method">要调用的方法名（<see cref="ControlCommandKind.InvokeMethod"/>）。</param>
/// <param name="Args">方法的参数，每个元素是一段 JSON 字面量。</param>
/// <param name="NeedResponse">脚本是否在等一个返回值；<see langword="false"/> 时结果区可以不回执。</param>
public sealed record ControlCommand(
    ControlCommandKind Kind,
    string? ControlId = null,
    string? Code = null,
    string? Method = null,
    string[]? Args = null,
    bool NeedResponse = false);

/// <summary>
/// 一条命令的执行结果。
/// </summary>
/// <remarks>
/// 【失败为什么不抛到调用方】命令要跨进程走一趟，中间任何一环（宿主退出、WebView 导航中、
/// 元素已被清空）都可能失败。把失败表达成返回值，调用点才能决定「这个失败要不要让脚本看见」——
/// <c>Focus()</c> 失败无非是焦点没动，<c>Eval()</c> 失败则是脚本拿不到值、必须报错。
/// <para>
/// 【为什么只有一个 <see cref="Value"/> 字段】求值的返回值在 JS 里可能是字符串、数字、
/// 对象、<c>undefined</c>；统一由结果区转成文本（对象走 JSON），脚本侧按需自己解析。
/// 为每种 JS 类型开一个字段，等于把 JS 的类型系统搬进 RPC 契约，收益只有「少一次 Parse」。
/// </para>
/// </remarks>
/// <param name="Ok">命令是否被结果区执行。</param>
/// <param name="Value">求值结果（仅 <see cref="ControlCommandKind.Eval"/> / <see cref="ControlCommandKind.InvokeMethod"/>）。</param>
/// <param name="Error">失败原因；成功时为 <see langword="null"/>。</param>
public sealed record ControlCommandResult(bool Ok, string? Value = null, string? Error = null)
{
    /// <summary>成功且没有返回值。</summary>
    public static ControlCommandResult Done() => new(true);

    /// <summary>成功并带回一个值。</summary>
    /// <param name="value">求值结果。</param>
    public static ControlCommandResult WithValue(string? value) => new(true, value);

    /// <summary>失败。</summary>
    /// <param name="error">失败原因。</param>
    public static ControlCommandResult Failed(string error) => new(false, null, error);
}

/// <summary>
/// 执行脚本命令的一端（结果区 / 前端）。
/// </summary>
/// <remarks>
/// 【为什么这个接口在抽象层】调用方向是「脚本 → 宿主 → 前端」，但接口本身由前端实现、
/// 由宿主持有。放在抽象层，宿主与前端都能引用，谁也不必引用对方的工程
/// （<c>UI</c> 不引用 <c>Runtime</c>、<c>Host</c> 不引用 <c>UI</c> 这两条约束才守得住）。
/// <para>
/// 【<paramref name="queryId"/> 为什么还要传】一个前端可能同时开着多个结果区（多个查询页签），
/// 命令只对发出它的那个查询有效。传 id 而不是让调用方自己路由：
/// 路由需要的信息（谁在跑）在宿主手里，前端手里只有「我这块结果区是谁的」。
/// </para>
/// </remarks>
public interface IControlCommandHost
{
    /// <summary>执行一条命令并返回结果。</summary>
    /// <param name="queryId">命令属于哪个查询。</param>
    /// <param name="command">命令内容。</param>
    /// <param name="cancellationToken">取消标记。</param>
    /// <returns>执行结果；前端不认识这个查询时返回失败而不是抛。</returns>
    Task<ControlCommandResult> RunCommandAsync(
        string queryId,
        ControlCommand command,
        CancellationToken cancellationToken);
}
