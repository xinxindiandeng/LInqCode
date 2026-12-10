namespace LINQPad.Controls;

/// <summary>超链接（参考实现的 <c>Hyperlink</c>）。</summary>
/// <remarks>
/// 【两种形态】<c>Hyperlink(text, href)</c> 渲染成普通外链；<c>Hyperlink(text, onClick)</c>
/// 把点击回传到脚本线程的委托上 —— 后者靠事件回传通道，与 <c>Button</c> 是同一条路。
/// <para>
/// 【点了会怎样】结果区目前没有拦截外链，<c>href</c> 形态点下去是 WebView 默认行为。
/// 等宿主补上「交系统浏览器打开」之前，别在结果区里点外链。
/// </para>
/// </remarks>
public class Hyperlink : Control
{
    private readonly bool _hasCallback;

    /// <summary>用文本与地址构造。</summary>
    /// <param name="text">链接文字。</param>
    /// <param name="href">目标地址。</param>
    public Hyperlink(string text, string href)
        : base("a")
    {
        Text = text;
        HRef = href;
    }

    /// <summary>用文本与点击回调构造。</summary>
    /// <remarks>
    /// 【为什么不输出 href】这类链接的语义是「点一下跑脚本」，跳转反而会打断用户。
    /// 没有 <c>href</c> 的 <c>&lt;a&gt;</c> 在浏览器里不显示手型，所以补一个 <c>cursor:pointer</c>，
    /// 否则用户根本不知道它可点。
    /// </remarks>
    /// <param name="text">链接文字。</param>
    /// <param name="onClick">点击回调。</param>
    public Hyperlink(string text, Action<Hyperlink> onClick)
        : base("a")
    {
        ArgumentNullException.ThrowIfNull(onClick);
        Text = text;
        Styles["cursor"] = "pointer";
        _hasCallback = true;
        Click += (_, _) => onClick(this);
    }

    /// <summary>目标地址。</summary>
    public string HRef
    {
        get => HtmlElement["href"] ?? string.Empty;
        set => HtmlElement["href"] = value;
    }

    /// <summary>是否要把点击回传给脚本。</summary>
    /// <remarks>
    /// 判据是「有没有人收这条消息」：带回调的构造算一个，脚本事后自己
    /// <c>link.Click += …</c> 也算一个。href 形态两者都没有时不必渲染 <c>data-lp-ctl</c>，
    /// 否则页面上每一次点击都会往宿主发一条没人认领的消息。
    /// </remarks>
    internal override bool IsInteractive => _hasCallback || HasClickHandler;

    /// <summary>链接文字。赋值会清掉已加的子控件。</summary>
    public string Text
    {
        get => InnerText;
        set
        {
            ChildControls.Clear();
            HtmlElement.InnerHtml = null;
            InnerText = value ?? string.Empty;
        }
    }

    /// <inheritdoc />
    protected override void RenderAttributes(System.Text.StringBuilder builder, HashSet<string> written)
    {
        if (HRef.Length > 0)
        {
            // HRef 的 setter 同时写进了 HtmlElement.Attributes，按「已输出名字」去重即可，
            // 不需要在字典输出那一侧维护一张「派生类会写哪些键」的名单。
            AppendIfNew(builder, written, "href", HRef);
        }
    }
}
