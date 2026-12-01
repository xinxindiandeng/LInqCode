using System.Text;

namespace LINQPad.Controls.Core;

/// <summary>
/// 控件的底层元素（参考实现的 <c>HtmlElement</c>）：元素名、属性、内外文本。
/// </summary>
/// <remarks>
/// 【数据在本地，行为走通道】参考实现通过 JS 桥直接读写浏览器里的真实元素，本仓库同样如此，
/// 但把两件事分开了：
/// <list type="bullet">
/// <item>纯数据（<see cref="Name"/> / <see cref="ID"/> / 属性表 / <see cref="InnerHtml"/> /
/// <see cref="InnerText"/> / <see cref="StyleAttribute"/>）在本对象上保存，渲染时进 HTML —— 脚本设它就有用。</item>
/// <item>需要对浏览器求值的成员（<c>Eval</c> / <c>Run</c> / <c>InvokeMethod</c> 等）走反向通道：
/// 发一条命令给结果区、由那边在 DOM 上执行。见 <c>HtmlElement.Script.cs</c>。</item>
/// </list>
/// <para>
/// 【为什么行为部分是 partial 拆出去的】这些成员的实现只有「拼命令 + 等结果」，
/// 与数据成员没有一行共用代码；挤在同一个文件里会让两类读者互相干扰
/// （想改渲染的读者要跳过二十个 JS 转发函数）。
/// </para>
/// </remarks>
public sealed partial class HtmlElement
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

    /// <summary>参考实现里把一段 DOM 操作合成一次批处理；本仓库逐条发送，故返回空作用域。</summary>
    /// <remarks>
    /// 保留它是因为脚本里有 <c>using (HtmlElement.CreateDumpContext()) { … }</c> 的写法，
    /// 删掉就是编译错误。批处理的意义是「减少往返」，而本仓库的命令是逐条投递 ——
    /// 语义上不冲突，性能上暂时不需要。
    /// </remarks>
    public static IDisposable CreateDumpContext() => EmptyScope.Instance;

    /// <summary>本元素在页面上的 DOM id（没有时为空串）。</summary>
    private string ElementId => ID ?? string.Empty;

    private sealed class EmptyScope : IDisposable
    {
        public static readonly EmptyScope Instance = new();

        public void Dispose()
        {
        }
    }
}
