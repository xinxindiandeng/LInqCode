using System.Globalization;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LINQPad.Controls.Core;

namespace LINQPad.Controls;

/// <summary>
/// 脚本侧控件的基类（参考实现的 <c>LINQPad.Controls.Control</c>）：持有一棵控件树，
/// 被 Dump 时整棵渲染成 HTML 注入结果区。
/// </summary>
/// <remarks>
/// 【这一层是「静态渲染」，不是「交互控件」】参考实现里 <c>Click</c> / <c>GotFocus</c> /
/// <c>TextInput</c> 这些事件由 WebView 的 JS 桥回传，脚本线程要能被挂起等待宿主回报。
/// 本仓库还没有那条通道，所以本批控件只会渲染、不会触发事件 ——
/// 事件成员先按原形状声明（脚本才能编译），真正会被触发的只有等通道建好之后的子类。
/// <para>
/// 【为什么实现 <see cref="IHtmlContent"/>】结果管道里「自带 HTML」的分派点只有
/// <c>ObjectNodeBuilder</c> 那一处；实现这个接口，控件就自动获得「Dump 出来是画面而不是
/// 一个叫 Div 的对象图」以及「能嵌进任意表达式」两件事，不必再给格式化器加分支。
/// </para>
/// <para>
/// 【成员为什么多是属性】参考实现用的是 public 字段（<c>Rows</c> / <c>Tag</c> / <c>HtmlElement</c>），
/// 本仓库的 CA1051 会把公开字段判成错误。改成只读属性后 <c>table.Rows.Add(…)</c>、
/// <c>control.Tag = 1</c> 这些写法完全不变，唯一的差别是不能再对它们取 <c>ref</c>（脚本里不存在这种用法）。
/// </para>
/// <para>
/// 【线程】控件树不保证线程安全：脚本侧单线程构建、渲染一次。有意在后台线程改控件内容的脚本，
/// 本批不支持（也没有 <c>IsMultithreaded</c> 对应的调度器）。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var table = new Table();
/// table.Rows.Add(new TableRow(new TableCell("A"), new TableCell("B")));
/// table.Dump();
/// </code>
/// </example>
public partial class Control : IHtmlContent
{
    private static int _idSeed;

    private readonly ControlCollection _children;
    private readonly StyleCollection _styles;
    private string? _renderedId;
    private volatile bool _isReady;

    /// <summary>用元素名与子控件构造。</summary>
    /// <param name="htmlElementName">HTML 元素名（<c>div</c> / <c>span</c> / …）。</param>
    /// <param name="children">子控件。</param>
    public Control(string htmlElementName, params Control[] children)
        : this(htmlElementName, (IEnumerable<Control>)children)
    {
    }

    /// <summary>用元素名与子控件序列构造。</summary>
    public Control(string htmlElementName, IEnumerable<Control> children)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlElementName);
        ArgumentNullException.ThrowIfNull(children);

        HtmlElement = new Core.HtmlElement(htmlElementName);
        _styles = new StyleCollection();
        CssChildRules = new StyleRuleSetCollection();
        _children = new ControlCollection(children);
    }

    /// <summary>用元素名与内部纯文本构造（文本会被转义）。</summary>
    public Control(string htmlElementName, string innerText)
        : this(htmlElementName, [])
    {
        HtmlElement.InnerText = innerText ?? string.Empty;
    }

    /// <summary>默认容器（<c>div</c>）。</summary>
    public Control(params Control[] children)
        : this("div", (IEnumerable<Control>)children)
    {
    }

    /// <summary>默认容器（<c>div</c>）。</summary>
    public Control(IEnumerable<Control> children)
        : this("div", children)
    {
    }

    /// <summary>脚本自己挂在控件上的数据（参考实现的 <c>Tag</c>）。</summary>
    public object? Tag { get; set; }

    /// <summary>底层元素：元素名、<c>id</c>、内联样式都在这里。</summary>
    /// <remarks>
    /// 读写 DOM 的那几个成员（<c>Eval</c> / <c>Run</c> / <c>InvokeScript</c>）需要 JS 桥，
    /// 本批一律抛 <see cref="NotSupportedException"/>；<c>Name</c> / <c>ID</c> /
    /// <c>InnerHtml</c> / <c>StyleAttribute</c> 这些纯数据成员照常可用。
    /// </remarks>
    public Core.HtmlElement HtmlElement { get; }

    /// <summary>子元素选择器规则（参考实现的 <c>CssChildRules</c>）。</summary>
    /// <remarks>
    /// 渲染时以「本控件的 <c>id</c> + 空格」为前缀拼成一段 <c>&lt;style&gt;</c>，
    /// 只在该控件自己作为 Dump 根节点时输出 —— 嵌套在别的控件里时浏览器不一定接受
    /// 内联 <c>&lt;style&gt;</c>，宁可少一段样式，也不产出结构非法的 HTML。
    /// </remarks>
    public StyleRuleSetCollection CssChildRules { get; }

    /// <summary>本元素的内联样式。</summary>
    public Core.IStyleCollection Styles => _styles;

    /// <summary>附加的 CSS 类名（多个用空格分隔）。</summary>
    public string CssClass { get; set; } = string.Empty;

    /// <summary>参考实现里表示「回调可能在别的线程触发」；本批没有调度器，仅作为标记保存。</summary>
    public bool IsMultithreaded { get; set; }

    /// <summary>是否已被结果区渲染。</summary>
    /// <remarks>
    /// 与 <see cref="IsReady"/> 同义：本仓库没有「开始渲染」与「渲染完成」之间的可观测差别
    /// （结果区是 WebView 一次性加载整页），所以两个成员读同一个标记。
    /// 标记由结果区回报的 <see cref="ControlEventKind.Ready"/> 翻转 ——
    /// 没绑 <see cref="Ready"/> 处理器的控件不会收到回报，这里会一直是 <see langword="false"/>。
    /// </remarks>
    public bool IsRendered => _isReady;

    /// <summary>是否已被结果区渲染完成（同 <see cref="IsRendered"/>）。</summary>
    public bool IsReady => _isReady;

    /// <summary>是否可用；<see langword="false"/> 时渲染成 <c>aria-disabled</c> + 半透明。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>是否可见；<see langword="false"/> 时渲染成 <c>display:none</c>。</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Tab 顺序。</summary>
    public int? TabIndex { get; set; }

    /// <summary>把焦点移到该控件上。</summary>
    /// <remarks>
    /// 这一条要求的是<b>反向通道</b>（脚本 → 宿主 → 浏览器执行 <c>element.focus()</c>），
    /// 与事件回传（浏览器 → 宿主 → 脚本）方向相反、机制也不同：本仓库目前只建了后者。
    /// 详见结果区文档里的「为什么 Focus 还没通」。
    /// </remarks>
    /// <exception cref="NotSupportedException">缺少「脚本 → 宿主」通道。</exception>
    public void Focus() =>
        throw new NotSupportedException("Focus() 需要「脚本 → 结果区」的反向通道，当前版本只支持事件回传。");

    /// <summary>点击。本批没有事件通道，声明它是为了让旧脚本能编译。</summary>
    public event EventHandler? Click;

    /// <summary>获得焦点。本批不会触发。</summary>
    public event EventHandler? GotFocus;

    /// <summary>失去焦点。本批不会触发。</summary>
    public event EventHandler? LostFocus;

    /// <summary>元素即将渲染。本批不会触发。</summary>
    public event EventHandler? Rendering;

    /// <summary>元素渲染完成。本批不会触发。</summary>
    public event EventHandler? Ready;

    /// <summary>参考实现里把未捕获异常送到该事件；本批不会触发。</summary>
    public event ThreadExceptionEventHandler? UnhandledException;

    /// <summary>触发 <see cref="Click"/>（供将来接入事件通道的派生类调用）。</summary>
    protected void OnClick() => Click?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="GotFocus"/>。</summary>
    protected void OnGotFocus() => GotFocus?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="LostFocus"/>。</summary>
    protected void OnLostFocus() => LostFocus?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="Ready"/>（元素在结果区渲染完成时）。</summary>
    protected void OnReady() => Ready?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="UnhandledException"/>。</summary>
    /// <param name="exception">要上报的异常。</param>
    protected void OnUnhandledException(Exception exception) =>
        UnhandledException?.Invoke(this, new ThreadExceptionEventArgs(exception));

    /// <summary>元素名（<c>div</c> / <c>span</c> / …）。</summary>
    protected string TagName => HtmlElement.Name;

    /// <summary>子控件。派生类按需用更具体的集合类型暴露出去。</summary>
    protected ControlCollection ChildControls => _children;

    /// <summary>本元素的纯文本内容（没有子控件时才有效）。</summary>
    protected string InnerText
    {
        get => HtmlElement.InnerText ?? string.Empty;
        set => HtmlElement.InnerText = value ?? string.Empty;
    }

    /// <summary>渲染成结果区 HTML。</summary>
    public string ToHtml()
    {
        var builder = new StringBuilder(128);
        EmitChildRules(builder);
        AttachToSession();
        RenderElement(builder);
        return builder.ToString();
    }

    /// <summary>
    /// 本控件是不是「需要把事件送回脚本」的那一类（<c>Button</c> / <c>TextBox</c> / …）。
    /// </summary>
    /// <remarks>
    /// 静态控件（<c>Div</c> / <c>Span</c> / <c>Table</c>）恒为 <see langword="false"/>：
    /// 它们也要有 <c>id</c>（<c>CssChildRules</c> 要用），但那个 <c>id</c> 不参与事件回传，
    /// 渲染时不必写 <c>data-lp-ctl</c>，也就不会在页面上留一堆没人收的消息。
    /// </remarks>
    internal virtual bool IsInteractive => false;

    /// <summary>是否绑了任意处理器（保活判断用；派生类覆写时要把自己的事件也算进去）。</summary>
    internal virtual bool HasHandlers =>
        Click is not null || GotFocus is not null || LostFocus is not null || Ready is not null;

    /// <summary>渲染 id：首次渲染时分配并写回 <see cref="Core.HtmlElement.ID"/>，之后复用。</summary>
    /// <remarks>
    /// 【为什么不在构造时分配】id 一旦分配就跟着控件走，而「同一个控件被 Dump 两次」
    /// 必须得到同一个 id —— 否则页面上会有两块元素、只有后一块能收到事件，
    /// 前一块点了没反应且看不出原因。分配后缓存在字段里就是为了这个。
    /// </remarks>
    /// <returns>交互控件的渲染 id；静态控件返回 <see langword="null"/>。</returns>
    internal string? EnsureRenderedId()
    {
        if (!IsInteractive)
        {
            return null;
        }

        if (_renderedId is { } existing)
        {
            return existing;
        }

        if (string.IsNullOrEmpty(HtmlElement.ID))
        {
            HtmlElement.ID = "lpctl-" + Interlocked.Increment(ref _idSeed).ToString(CultureInfo.InvariantCulture);
        }

        _renderedId = HtmlElement.ID;
        return _renderedId;
    }

    /// <summary>
    /// 把一条来自结果区的事件应用到本控件：先同步状态，再触发处理器。
    /// </summary>
    /// <remarks>
    /// 【顺序不能反】处理器里读 <c>textBox.Text</c> 必须读到<b>新</b>值 ——
    /// 参考实现里浏览器早就把值改了，脚本读到的是用户刚输入的内容。
    /// 先触发再同步，脚本作者会看到「输入框显示 abc、Text 还是空」，
    /// 而这种错只在真点一下时才出现，单测发现不了。
    /// </remarks>
    /// <param name="controlEvent">事件载荷。</param>
    internal virtual void ApplyEvent(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);
        switch (controlEvent.Kind)
        {
            case ControlEventKind.Click:
                OnClick();
                break;
            case ControlEventKind.Focus:
                OnGotFocus();
                break;
            case ControlEventKind.Blur:
                OnLostFocus();
                break;
            case ControlEventKind.Ready:
                _isReady = true;
                OnReady();
                break;
            default:
                // 文本 / 勾选 / 选中 / 数值这几类只有具体控件认得，基类不做猜测。
                break;
        }
    }

    /// <summary>把自己登记到当前查询的事件调度器（没有查询在跑时什么都不做）。</summary>
    private void AttachToSession()
    {
        // 优先用当前查询的 writer；没有查询在跑时退回异步流上的调度器（局部渲染 / 测试）。
        var dispatcher = LinqCode.Runtime.Results.ResultsWriter.Current?.Dispatcher
            ?? LinqCode.Runtime.Controls.ScriptDispatcher.Current;
        dispatcher?.Attach(this);
    }

    /// <summary>同一控件的纯文本形态（剪贴板兜底、WebView 不可用时使用）。</summary>
    public string ToPlainText() => BuildPlainText();

    /// <inheritdoc />
    public override string ToString() => ToHtml();
}
