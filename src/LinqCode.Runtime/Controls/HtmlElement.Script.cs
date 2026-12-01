using System.Text.Json;
using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Controls;

namespace LINQPad.Controls.Core;

/// <summary>
/// <see cref="HtmlElement"/> 的浏览器交互部分：求值、调方法、复制、事件监听。
/// </summary>
/// <remarks>
/// 【这些成员现在真的会执行】它们发一条 <see cref="ControlCommand"/> 给结果区，
/// 由结果区在 DOM 上执行（<c>element.eval</c> / <c>element.method(...)</c> / <c>navigator.clipboard</c>），
/// 需要值的时候再等回执。脚本侧不拼 JS：拼 JS 就要处理引号、转义、参数编码，
/// 而那些只有真正拿到元素的另一端才做得对。
/// <para>
/// 【同步成员为什么要等】参考实现的 <c>Eval</c> 就是同步返回 <see langword="string"/> 的。
/// 改成异步会破坏所有已有脚本；同步等一条跨进程消息是这个签名唯一的实现方式
/// （等待有上限，见 <c>ControlInterop.Timeout</c>）。
/// </para>
/// <para>
/// 【事件监听还没通】<c>AddEventListener</c> / <c>AttachEventHandler</c> 六个成员仍抛
/// <see cref="NotSupportedException"/>：它们要求「浏览器把任意事件名回传给脚本」，
/// 而回传协议目前只认固定的几种事件种类（<c>ControlEventKind</c>）。
/// 这是事件通道的扩展，不是命令通道能补的。
/// </para>
/// </remarks>
public sealed partial class HtmlElement
{
    /// <summary>把元素内容复制到剪贴板。</summary>
    /// <remarks>走浏览器的剪贴板 API；失败（无权限、非安全上下文）只记调试输出，不影响脚本继续跑。</remarks>
    public void CopyClipboard() =>
        ControlInterop.SendOrDefault(
            new ControlCommand(ControlCommandKind.Copy, RequireElementId("CopyClipboard()")),
            "HtmlElement.CopyClipboard()");

    /// <summary>在元素上调用一个 JS 方法并取回结果。</summary>
    /// <param name="methodName">方法名。</param>
    /// <param name="args">参数（按 JSON 编码后送过去）。</param>
    /// <returns>方法返回值转换成的文本；<c>undefined</c> 时为 <see langword="null"/>。</returns>
    public object? InvokeMethod(string methodName, params object[] args) =>
        Invoke(methodName, args, needReturnValue: true);

    /// <summary>在元素上调用一个 JS 方法。</summary>
    /// <param name="needReturnValue">是否等返回值。</param>
    /// <param name="methodName">方法名。</param>
    /// <param name="args">参数。</param>
    public object? InvokeMethod(bool needReturnValue, string methodName, params object[] args) =>
        Invoke(methodName, args, needReturnValue);

    /// <summary>在元素上跑一段脚本并取回结果。</summary>
    /// <param name="script">脚本体。</param>
    /// <param name="args">脚本里通过 <c>arguments</c> 访问的参数。</param>
    public object? InvokeScript(string script, params object[] args) =>
        EvalScript(script, args, needReturnValue: true);

    /// <summary>在元素上跑一段脚本。</summary>
    /// <param name="needReturnValue">是否等返回值。</param>
    /// <param name="scriptName">脚本体。</param>
    /// <param name="args">脚本参数。</param>
    public object? InvokeScript(bool needReturnValue, string scriptName, params object[] args) =>
        EvalScript(scriptName, args, needReturnValue);

    /// <summary>对元素求值一段 JS 表达式。</summary>
    /// <param name="javaScript">表达式。</param>
    /// <returns>结果的文本形态；求值失败会抛 <see cref="NotSupportedException"/>。</returns>
    public string? Eval(string javaScript) =>
        ControlInterop.SendForValue(
            new ControlCommand(ControlCommandKind.Eval, RequireElementId("Eval()"), javaScript, NeedResponse: true),
            "HtmlElement.Eval()");

    /// <summary>对元素异步求值一段 JS 表达式。</summary>
    /// <param name="javaScript">表达式。</param>
    public async Task<string?> EvalAsync(string javaScript)
    {
        var result = await ControlInterop.SendAsync(
                new ControlCommand(ControlCommandKind.Eval, RequireElementId("EvalAsync()"), javaScript, NeedResponse: true),
                "HtmlElement.EvalAsync()")
            .ConfigureAwait(false);
        return result.Value;
    }

    /// <summary>在元素上执行一段 JS（不等回执）。</summary>
    /// <param name="javaScript">语句。</param>
    public void Run(string javaScript) => RunCore(javaScript);

    /// <summary>在元素上执行一段 JS。</summary>
    /// <param name="waitForResponse">是否等回执（本仓库的命令通道总会在执行后回执，此参数仅表示脚本侧等不等）。</param>
    /// <param name="javaScript">语句。</param>
    public void Run(bool waitForResponse, string javaScript) => RunCore(javaScript, waitForResponse);

    /// <summary>调用一个方法并取回结果（参考实现里「已注册的方法」即元素上的方法）。</summary>
    /// <param name="methodName">方法名。</param>
    /// <param name="args">参数。</param>
    public string? EvalMethod(string methodName, params object[] args) =>
        Invoke(methodName, args, needReturnValue: true) as string;

    /// <summary>调用一个方法（不等回执）。</summary>
    /// <param name="methodName">方法名。</param>
    /// <param name="args">参数。</param>
    public void RunMethod(string methodName, params object[] args) =>
        Invoke(methodName, args, needReturnValue: false);

    /// <summary>调用一个方法。</summary>
    /// <param name="waitForResponse">是否等回执。</param>
    /// <param name="methodName">方法名。</param>
    /// <param name="args">参数。</param>
    public void RunMethod(bool waitForResponse, string methodName, params object[] args) =>
        Invoke(methodName, args, waitForResponse);

    /// <summary>在 <c>window</c> 上调用一个方法并取回结果。</summary>
    /// <param name="functionName">函数名。</param>
    /// <param name="args">参数。</param>
    public string? EvalMethodOnWindow(string functionName, params object[] args) =>
        InvokeOnWindow(functionName, args, needReturnValue: true) as string;

    /// <summary>在 <c>window</c> 上调用一个方法（不等回执）。</summary>
    /// <param name="functionName">函数名。</param>
    /// <param name="args">参数。</param>
    public void RunMethodOnWindow(string functionName, params object[] args) =>
        InvokeOnWindow(functionName, args, needReturnValue: false);

    /// <summary>在 <c>window</c> 上调用一个方法。</summary>
    /// <param name="waitForResponse">是否等回执。</param>
    /// <param name="functionName">函数名。</param>
    /// <param name="args">参数。</param>
    public void RunMethodOnWindow(bool waitForResponse, string functionName, params object[] args) =>
        InvokeOnWindow(functionName, args, waitForResponse);

    /// <summary>挂一个事件处理器（需要「任意事件名回传」的协议，本版未实现）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="handler">处理器。</param>
    /// <exception cref="NotSupportedException">回传协议只支持固定的事件种类。</exception>
    public void AttachEventHandler(string eventName, EventHandler handler) => throw ListenerNotSupported();

    /// <summary>加一个事件监听（需要「任意事件名回传」的协议，本版未实现）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="handler">处理器。</param>
    /// <exception cref="NotSupportedException">回传协议只支持固定的事件种类。</exception>
    public void AddEventListener(string eventName, EventHandler handler) => throw ListenerNotSupported();

    /// <summary>加一个带属性回传的事件监听（需要「任意事件名回传」的协议，本版未实现）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="eventProperties">要回传的事件属性。</param>
    /// <param name="handler">处理器。</param>
    /// <exception cref="NotSupportedException">回传协议只支持固定的事件种类。</exception>
    public void AddEventListener(string eventName, string[] eventProperties, EventHandler<PropertyEventArgs> handler) =>
        throw ListenerNotSupported();

    /// <summary>卸事件处理器（本版未实现）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="handler">处理器。</param>
    /// <exception cref="NotSupportedException">回传协议只支持固定的事件种类。</exception>
    public void DetachEventHandler(string eventName, EventHandler handler) => throw ListenerNotSupported();

    /// <summary>移除事件监听（本版未实现）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="handler">处理器。</param>
    /// <exception cref="NotSupportedException">回传协议只支持固定的事件种类。</exception>
    public void RemoveEventListener(string eventName, EventHandler handler) => throw ListenerNotSupported();

    /// <summary>移除带属性回传的事件监听（本版未实现）。</summary>
    /// <param name="eventName">事件名。</param>
    /// <param name="eventProperties">要回传的事件属性。</param>
    /// <param name="handler">处理器。</param>
    /// <exception cref="NotSupportedException">回传协议只支持固定的事件种类。</exception>
    public void RemoveEventListener(string eventName, string[] eventProperties, EventHandler<PropertyEventArgs> handler) =>
        throw ListenerNotSupported();

    private void RunCore(string javaScript, bool waitForResponse = false)
    {
        var command = new ControlCommand(
            ControlCommandKind.Run,
            RequireElementId("Run()"),
            javaScript,
            NeedResponse: waitForResponse);

        if (waitForResponse)
        {
            ControlInterop.Send(command, "HtmlElement.Run()");
            return;
        }

        ControlInterop.SendOrDefault(command, "HtmlElement.Run()");
    }

    private object? Invoke(string methodName, object[] args, bool needReturnValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
        var command = new ControlCommand(
            ControlCommandKind.InvokeMethod,
            RequireElementId("InvokeMethod()"),
            Method: methodName,
            Args: ToJsonArgs(args),
            NeedResponse: needReturnValue);

        return needReturnValue
            ? ControlInterop.SendForValue(command, "HtmlElement.InvokeMethod()")
            : SendWithoutWaiting(command, "HtmlElement.InvokeMethod()");
    }

    private object? InvokeOnWindow(string functionName, object[] args, bool needReturnValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);

        // 没有元素 id 表示「作用域是 window」：结果区据此把调用拼成 window.fn(...)。
        var command = new ControlCommand(
            ControlCommandKind.InvokeMethod,
            ControlId: null,
            Method: functionName,
            Args: ToJsonArgs(args),
            NeedResponse: needReturnValue);

        return needReturnValue
            ? ControlInterop.SendForValue(command, "HtmlElement.EvalMethodOnWindow()")
            : SendWithoutWaiting(command, "HtmlElement.EvalMethodOnWindow()");
    }

    private object? EvalScript(string script, object[] args, bool needReturnValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        var command = new ControlCommand(
            ControlCommandKind.Eval,
            RequireElementId("InvokeScript()"),
            script,
            Args: ToJsonArgs(args),
            NeedResponse: needReturnValue);

        return needReturnValue
            ? ControlInterop.SendForValue(command, "HtmlElement.InvokeScript()")
            : SendWithoutWaiting(command, "HtmlElement.InvokeScript()");
    }

    private static object? SendWithoutWaiting(ControlCommand command, string memberName)
    {
        ControlInterop.SendOrDefault(command, memberName);
        return null;
    }

    /// <summary>元素在页面上必须有 id，否则命令不知道该作用在谁身上。</summary>
    private string RequireElementId(string memberName) =>
        ElementId.Length > 0
            ? ElementId
            : throw new InvalidOperationException(
                $"{memberName}: 元素还没有 id（控件未渲染，或渲染时没有分配），无法在页面上定位它。");

    /// <summary>把参数按 JSON 编码：结果区只负责拼进 JS，不再解释类型。</summary>
    private static string[]? ToJsonArgs(object[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return null;
        }

        var encoded = new string[args.Length];
        for (var i = 0; i < args.Length; i++)
        {
            // 用泛型 object 重载：STJ 对声明为 object 的值会取运行时类型，
            // 否则匿名对象、枚举、DateTime 都会被写成 {} 或一个裸数字。
            encoded[i] = JsonSerializer.Serialize(
                args[i],
                args[i]?.GetType() ?? typeof(object),
                SerializerOptions);
        }

        return encoded;
    }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        // 中文参数（比如把一段中文文本塞进 JS 里查找）不该被转成 \uXXXX：
        // 转义只是编码差异，但在脚本侧调试时看不到原文，排查成本远高于那几个字节。
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private static NotSupportedException ListenerNotSupported() =>
        new("事件监听需要「任意事件名回传」的协议（浏览器 → 脚本），"
            + "当前回传通道只支持点击 / 输入 / 勾选等固定事件种类。");
}
