namespace LINQPad.Controls;

/// <summary>超链接（参考实现的 <c>Hyperlink</c>）。</summary>
/// <remarks>
/// 【只支持 href 形态】参考实现还有 <c>Hyperlink(text, onClick)</c>：点一下回调脚本里的委托。
/// 那需要结果区把点击回传给脚本线程，本批没有这条通道，所以这个重载在构造时就抛
/// <see cref="NotSupportedException"/> —— 渲染一个「点了没反应」的链接比报错更浪费时间。
/// <para>
/// 【点了会怎样】目前结果区没有拦截链接点击（<c>Util.Markdown</c> 产出的链接也一样），
/// 点下去是 WebView 默认行为。等宿主补上「交系统浏览器打开」之前，别在结果区里点外链。
/// </para>
/// </remarks>
public class Hyperlink : Control
{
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
    /// <param name="text">链接文字。</param>
    /// <param name="onClick">点击回调。</param>
    /// <exception cref="NotSupportedException">需要结果区事件通道，本批未实现。</exception>
    public Hyperlink(string text, Action<Hyperlink> onClick)
        : base("a")
    {
        ArgumentNullException.ThrowIfNull(onClick);
        throw new NotSupportedException(
            "Hyperlink(text, onClick) 需要结果区事件通道（点击回传到脚本线程），当前版本只支持 Hyperlink(text, href)。");
    }

    /// <summary>目标地址。</summary>
    public string HRef
    {
        get => HtmlElement["href"] ?? string.Empty;
        set => HtmlElement["href"] = value;
    }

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
    protected override void RenderAttributes(System.Text.StringBuilder builder)
    {
        if (HRef.Length > 0)
        {
            AppendAttribute(builder, "href", HRef);
        }
    }
}
