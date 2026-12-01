using System.Text;

namespace LINQPad.Controls.Core;

/// <summary>
/// 控件的底层元素（参考实现的 <c>HtmlElement</c>）：元素名、属性、内外文本。
/// </summary>
/// <remarks>
/// 【纯数据部分照常可用，DOM 部分一律抛】参考实现通过 JS 桥直接读写浏览器里的真实元素，
/// 所以 <c>InnerHtml</c> / <c>Eval</c> / <c>AddEventListener</c> 全都是「发给浏览器」的调用。
/// 本仓库没有那条通道，于是一分为二：
/// <list type="bullet">
/// <item>纯数据（<see cref="Name"/> / <see cref="ID"/> / 属性表 / <see cref="InnerHtml"/> /
/// <see cref="InnerText"/> / <see cref="StyleAttribute"/>）在本对象上保存，渲染时进 HTML —— 脚本设它就有用。</item>
/// <item>需要对浏览器求值的成员一律抛 <see cref="NotSupportedException"/>，并在消息里写清原因 ——
/// 静默返回 <see langword="null"/> 会让脚本以为「元素是空的」，比直接失败更难查。</item>
/// </list>
/// </remarks>
public sealed class HtmlElement
{
    private readonly Dictionary<string, string> _attributes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>用元素名构造。</summary>
    /// <param name="name">HTML 元素名。</param>
    public HtmlElement(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>元素名（<c>div</c> / <c>span</c> / …）。</summary>
    public string Name { get; }

    /// <summary>元素的 <c>id</c>；为空时不输出该属性。</summary>
    public string? ID
    {
        get => GetAttribute("id");
        set => SetAttribute("id", value ?? string.Empty);
    }

    /// <summary>按名读写属性。</summary>
    /// <param name="name">属性名。</param>
    public string? this[string name]
    {
        get => GetAttribute(name);
        set => SetAttribute(name, value ?? string.Empty);
    }

    /// <summary>元素内部的 HTML（原样输出，不转义）。</summary>
    /// <remarks>
    /// 它会覆盖控件自己的子控件内容：两者都写时以这里为准，否则「设了 InnerHtml 却看不到」更莫名其妙。
    /// </remarks>
    public string? InnerHtml { get; set; }

    /// <summary>元素内部的纯文本（渲染前会被转义）。</summary>
    public string? InnerText { get; set; }

    /// <summary>内联样式串（<c>color:red</c>），与 <c>Control.Styles</c> 是两条独立的路。</summary>
    /// <remarks>两者都存在时以 <c>Control.Styles</c> 为准（它是结构化入口，渲染时先说它）。</remarks>
    public string? StyleAttribute { get; set; }

    /// <summary>取一个属性；不存在时返回 <see langword="null"/>。</summary>
    public string? GetAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _attributes.TryGetValue(name, out var value) ? value : null;
    }

    /// <summary>
    /// 属性表快照（渲染时逐个写进开始标签）。
    /// </summary>
    /// <remarks>
    /// 【为什么必须渲染】脚本里 <c>control.HtmlElement["data-x"] = "1"</c> 是公开文档里的写法，
    /// 不输出等于「设了没反应」—— 这类静默失败在脚本侧完全看不出来。
    /// <c>id</c> / <c>class</c> / <c>style</c> 由 <c>Control</c> 自己管，渲染时会跳过这里的同名项。
    /// </remarks>
    internal IReadOnlyDictionary<string, string> Attributes => _attributes;

    /// <summary>设一个属性；值为空等价于移除（避免渲染出 <c>href=""</c> 这种半截属性）。</summary>
    public void SetAttribute(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (string.IsNullOrEmpty(value))
        {
            _attributes.Remove(name);
            return;
        }

        _attributes[name] = value;
    }

    /// <summary>设一个属性并等待浏览器确认。</summary>
    /// <param name="waitForCompletion">本批忽略：没有回执可等。</param>
    public void SetAttribute(string name, string value, bool waitForCompletion) => SetAttribute(name, value);

    /// <summary>渲染成元素自身的开始标签片段（调试用）。</summary>
    public string ToElementString()
    {
        var tag = new StringBuilder("<").Append(Name);
        foreach (var attribute in _attributes)
        {
            tag.Append(' ').Append(attribute.Key).Append("=\"").Append(attribute.Value).Append('"');
        }

        return tag.Append('>').ToString();
    }

    /// <inheritdoc />
    public override string ToString() => ToElementString();

    /// <summary>参考实现里把一段 DOM 操作合成一次批处理；本批没有 DOM，返回空作用域。</summary>
    public static IDisposable CreateDumpContext() => EmptyScope.Instance;

    /// <summary>挂一个事件处理器（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void AttachEventHandler(string eventName, EventHandler handler) => throw InteropNotSupported();

    /// <summary>加一个事件监听（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void AddEventListener(string eventName, EventHandler handler) => throw InteropNotSupported();

    /// <summary>加一个带属性回传的事件监听（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void AddEventListener(string eventName, string[] eventProperties, EventHandler<PropertyEventArgs> handler) =>
        throw InteropNotSupported();

    /// <summary>卸事件处理器（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void DetachEventHandler(string eventName, EventHandler handler) => throw InteropNotSupported();

    /// <summary>移除事件监听（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void RemoveEventListener(string eventName, EventHandler handler) => throw InteropNotSupported();

    /// <summary>移除带属性回传的事件监听（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void RemoveEventListener(string eventName, string[] eventProperties, EventHandler<PropertyEventArgs> handler) =>
        throw InteropNotSupported();

    /// <summary>把元素内容复制到剪贴板（需 UI 线程与 DOM）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void CopyClipboard() => throw InteropNotSupported();

    /// <summary>在元素上调用一个 JS 方法（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public object? InvokeMethod(string methodName, params object[] args) => throw InteropNotSupported();

    /// <summary>在元素上调用一个 JS 方法，可选择不等返回值（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public object? InvokeMethod(bool needReturnValue, string methodName, params object[] args) =>
        throw InteropNotSupported();

    /// <summary>在元素上跑一段脚本（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public object? InvokeScript(string script, params object[] args) => throw InteropNotSupported();

    /// <summary>在元素上跑一段脚本，可选择不等返回值（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public object? InvokeScript(bool needReturnValue, string scriptName, params object[] args) =>
        throw InteropNotSupported();

    /// <summary>对元素求值一段 JS 表达式（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public string? Eval(string javaScript) => throw InteropNotSupported();

    /// <summary>对元素异步求值一段 JS 表达式（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public Task<string?> EvalAsync(string javaScript) => throw InteropNotSupported();

    /// <summary>在元素上执行一段 JS（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void Run(string javaScript) => throw InteropNotSupported();

    /// <summary>在元素上执行一段 JS，可选择等待回应（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void Run(bool waitForResponse, string javaScript) => throw InteropNotSupported();

    /// <summary>求值一个已注册的方法（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public string? EvalMethod(string methodName, params object[] args) => throw InteropNotSupported();

    /// <summary>执行一个已注册的方法（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void RunMethod(string methodName, params object[] args) => throw InteropNotSupported();

    /// <summary>执行一个已注册的方法，可选择等待回应（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void RunMethod(bool waitForResponse, string methodName, params object[] args) => throw InteropNotSupported();

    /// <summary>在 <c>window</c> 上求值一个方法（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public string? EvalMethodOnWindow(string functionName, params object[] args) => throw InteropNotSupported();

    /// <summary>在 <c>window</c> 上执行一个方法（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void RunMethodOnWindow(string functionName, params object[] args) => throw InteropNotSupported();

    /// <summary>在 <c>window</c> 上执行一个方法，可选择等待回应（需 JS 桥）。</summary>
    /// <exception cref="NotSupportedException">本批未实现。</exception>
    public void RunMethodOnWindow(bool waitForResponse, string functionName, params object[] args) =>
        throw InteropNotSupported();

    private static NotSupportedException InteropNotSupported() =>
        new("该成员需要结果区脚本通道（JS 桥），当前版本只支持静态渲染。");

    private sealed class EmptyScope : IDisposable
    {
        public static readonly EmptyScope Instance = new();

        public void Dispose()
        {
        }
    }
}
