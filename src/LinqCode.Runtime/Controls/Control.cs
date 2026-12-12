using System.Globalization;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Runtime.Controls;
using LINQPad.Controls.Core;

namespace LINQPad.Controls;

/// <summary>
/// 脚本侧控件的基类（参考实现的 <c>LINQPad.Controls.Control</c>）：持有一棵控件树，
/// 被 Dump 时整棵渲染成 HTML 注入结果区。
/// </summary>
/// <remarks>
/// <para>
/// 【两个方向各有一条通道】事件回传（浏览器 → 宿主 → 脚本）由结果区脚本的
/// <c>data-lp-ctl</c> 属性 + <c>ScriptDispatcher</c> 串行队列完成；
/// 反向命令（脚本 → 宿主 → 浏览器）由 <c>ControlInterop</c> 发 <c>ControlCommand</c>、
/// 结果区翻译成一段 JS 后求值。两个方向都是「一问一答」，但一个由用户操作发起、一个由脚本发起。
/// </para>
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

    /// <summary>底层元素：元素名、<c>id</c>、内联样式，以及向浏览器求值的那一族成员。</summary>
    /// <remarks>
    /// <c>Name</c> / <c>ID</c> / <c>InnerHtml</c> / <c>StyleAttribute</c> 这些纯数据在本对象上保存，
    /// 渲染时进 HTML；<c>Eval</c> / <c>Run</c> / <c>InvokeScript</c> 走反向命令交给结果区执行。
    /// 控件还没渲染时后者会明确失败 —— 页面上没有元素，JS 无从谈起。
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
    /// 【需要先渲染】聚焦的前提是页面上真有这个元素。控件没被 Dump 过时
    /// <see cref="EnsureRenderedId"/> 不会分配 id（它只在渲染路径上分配），
    /// 此时发命令等于让浏览器找一个不存在的元素 —— 失败原因要写清楚，
    /// 否则脚本作者只会看到「焦点没动」。
    /// <para>
    /// 【JS 报错不抛，通道断了才抛】焦点没移过去不影响脚本继续跑（参考实现里这个成员也是发出去不等回执），
    /// 结果区拒绝执行只留一条调试输出；但结果区<b>完全不回应</b>会抛 <see cref="TimeoutException"/> ——
    /// 那说明通道断了，继续往下跑只会看到一个已经失效的结果区。
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">控件尚未渲染到结果区。</exception>
    public void Focus() =>
        ControlInterop.SendOrDefault(
            new ControlCommand(ControlCommandKind.Focus, RequireRenderedId("Control.Focus()")),
            "Control.Focus()");

    /// <summary>
    /// 取渲染时分配的 id；控件还没渲染时报错并说明原因，同时补一次会话登记。
    /// </summary>
    /// <remarks>
    /// 【为什么做成一个方法】<c>Focus</c> / <c>SelectAll</c> / 将来的 <c>ScrollIntoView</c>
    /// 都要先回答同一个问题：这个控件在页面上叫什么。写三遍就会长成三种口径
    /// （比如某处退回 <c>HtmlElement.ID</c>、某处不退回），而这类差别只在「给静态控件手动设了 id」
    /// 这种少见写法上才暴露出来。
    /// </remarks>
    /// <param name="memberName">调用者名字，只用于异常消息。</param>
    /// <exception cref="InvalidOperationException">控件尚未渲染、也没有可用的 id。</exception>
    internal string RequireRenderedId(string memberName)
    {
        // 交互控件的 id 在渲染时缓存进 _renderedId；静态控件（Div / Span）不参与事件回传，
        // 它们只有在脚本自己设过 ID 或配置了 CssChildRules 时才有 id —— 两条一起看，
        // 否则「给 Div 设了 ID 再 Focus」会被误判成「还没渲染」。
        var id = _renderedId is { Length: > 0 } rendered ? rendered : HtmlElement.ID;
        if (string.IsNullOrEmpty(id))
        {
            throw new InvalidOperationException(
                $"{memberName}: 控件还没有渲染到结果区（或被 Dump 之前调用了它），"
                + "此时页面上没有可操作的元素。静态控件请先显式设置 HtmlElement.ID。");
        }

        // 渲染之后再调是常见写法（脚本先 Dump 一排控件，随后聚焦 / 全选第一个）：
        // 这里补一次登记，让「已经渲染过的控件」也能被命令找到。
        AttachToSession();
        return id;
    }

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

    /// <summary>把自己登记到当前查询的事件调度器（没有查询在跑时什么都不做）。</summary>
    private void AttachToSession()
    {
        // 优先用当前查询的 writer；没有查询在跑时退回异步流上的调度器（局部渲染 / 测试）。
        var dispatcher = LinqCode.Runtime.Results.ResultsWriter.Current?.Dispatcher
            ?? LinqCode.Runtime.Controls.ScriptDispatcher.Current;
        dispatcher?.Attach(this);
    }

    /// <summary>同一控件的纯文本形态（剪贴板兜底、WebView 不可用时使用）。</summary>
    /// <remarks>
    /// 先用控件树的直接拼接（<see cref="BuildPlainText"/>，精确且便宜）；它给不出内容时
    /// 退到「渲染一次 HTML 再压平」。后一条路是必需的：<c>Literal</c> 的正文在 innerHTML、
    /// <c>SelectBox</c> 的选项在子元素、<c>Table</c> 的单元格是 <c>TableCell</c> 的孩子 ——
    /// 这些控件自己的 <c>InnerText</c> 都是空的，只靠拼接会得到空字符串，
    /// 于是 CLI 与 WebView 降级面板里整块内容消失（实测：表格、div、栈面板全空）。
    /// </remarks>
    public string ToPlainText()
    {
        var text = BuildPlainText();
        return text.Length > 0 ? text : LinqCode.Core.Text.HtmlToText.Convert(ToHtml());
    }

    /// <inheritdoc />
    public override string ToString() => ToHtml();
}
