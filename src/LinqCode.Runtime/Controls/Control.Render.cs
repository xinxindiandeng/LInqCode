using System.Globalization;
using System.Net;
using System.Text;

namespace LINQPad.Controls;

// 渲染：元素开闭标签、属性、子控件与内联样式，全部在这一个文件里。
public partial class Control
{
    /// <summary>渲染整个元素：开标签 + 内容 + 闭标签。自闭合元素（<c>img</c>）需要重写它。</summary>
    protected virtual void RenderElement(StringBuilder builder)
    {
        // 这是「即将渲染」唯一可信的时刻：HTML 正是从这里开始拼的。
        OnRendering();
        builder.Append('<').Append(TagName);
        RenderAttributesWithCommon(builder);

        // <c>input</c> / <c>img</c> 这类 void 元素没有内容也没有闭合标签。
        // 写成 <c> &lt;input … /&gt;</c>：HTML5 接受这个斜杠，严格 XML 解析器也接受 ——
        // 只写 <c>&lt;input&gt;</c> 在浏览器里没事，在 XML 解析器（以及 Arc 自己的遍历器）里是错误。
        if (IsVoidElement)
        {
            builder.Append(" />");
            return;
        }

        builder.Append('>');
        RenderBody(builder);
        builder.Append("</").Append(TagName).Append('>');
    }

    /// <summary>
    /// 本元素在 HTML 里是否不允许有内容与闭合标签（<c>input</c> / <c>img</c> / <c>br</c> …）。
    /// </summary>
    /// <remarks>
    /// 用标签名判定而不是让每个派生类各自声明：漏声明的表现是一条无法被严格解析的产物，
    /// 而这件事只与标签名有关，与控件类怎么组织无关。
    /// </remarks>
    protected bool IsVoidElement => TagName is "input" or "img" or "br" or "hr" or "meta" or "link" or "area" or "base" or "col" or "embed" or "source" or "track" or "wbr";

    /// <summary>
    /// 先写元素特有属性（<c>href</c> / <c>srcdoc</c> / <c>colspan</c> …），再写通用属性与
    /// <see cref="Core.HtmlElement.Attributes"/>，同名属性只输出一次。
    /// </summary>
    /// <remarks>
    /// 【为什么靠「已输出名字」而不是白名单】<c>Hyperlink.HRef</c>、<c>IFrame.SrcDoc</c> 这类
    /// setter 同时把值写进了 <see cref="Core.HtmlElement.Attributes"/>，于是「衍生类属性」与
    /// 「字典属性」是同一份值的两个来源。白名单要随着每个新控件同步维护，漏一个就变成
    /// <c>href="x" href="x"</c>；按本次实际写出的名字去重，天然不会漏。
    /// </remarks>
    protected void RenderAttributesWithCommon(StringBuilder builder)
    {
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        RenderAttributes(builder, written);
        AppendCommonAttributes(builder, written);
    }

    /// <summary>触发 <see cref="Rendering"/>；由 <see cref="RenderElement"/> 在拼标记前调用。</summary>
    protected void OnRendering() => Rendering?.Invoke(this, EventArgs.Empty);

    /// <summary>追加元素特有的属性（<c>href</c> / <c>colspan</c> / …）。</summary>
    /// <param name="builder">目标缓冲区。</param>
    /// <param name="written">已输出的属性名；重名时不要再写（否则同一个属性会出现在标签里两次）。</param>
    protected virtual void RenderAttributes(StringBuilder builder, HashSet<string> written)
    {
    }

    /// <summary>渲染元素内容：原样 HTML 优先，其次铺子控件，最后输出转义后的文本。</summary>
    /// <remarks>
    /// 三条路的优先级写成固定的：都设过时以 <see cref="Core.HtmlElement.InnerHtml"/> 为准
    /// —— 「设了内容却看不到」比「两个都看到」更难排查，宁可只留一条。
    /// </remarks>
    protected virtual void RenderBody(StringBuilder builder)
    {
        if (HtmlElement.InnerHtml is { } raw)
        {
            builder.Append(raw);
            return;
        }

        if (_children.Count > 0)
        {
            RenderChildren(builder);
            return;
        }

        builder.Append(WebUtility.HtmlEncode(InnerText));
    }

    /// <summary>渲染全部子控件。</summary>
    /// <remarks>
    /// 走 <see cref="RenderInto"/> 而不是 <see cref="ToHtml"/>：后者会额外吐一段
    /// <c>&lt;style&gt;</c>，把 <c>&lt;style&gt;</c> 塞进 <c>&lt;span&gt;</c> 里浏览器会当文本处理。
    /// </remarks>
    protected void RenderChildren(StringBuilder builder)
    {
        foreach (var child in _children)
        {
            child.RenderInto(builder);
        }
    }

    /// <summary>渲染本元素（同 <see cref="ToHtml"/> 但不发 <c>&lt;style&gt;</c> 前缀）。</summary>
    /// <remarks>
    /// 供「自己的子元素不是 <c>Children</c>」的派生类使用（<c>Table</c> 铺的是 <c>Rows</c>）。
    /// 之所以做成 <c>internal</c> 而不是 <c>protected</c>：受保护成员只允许通过「本类或其派生类」
    /// 的实例访问，<c>Table</c> 要渲染的是同级的 <c>TableRow</c>，走 <c>protected</c> 会编译不过。
    /// </remarks>
    internal void RenderInto(StringBuilder builder)
    {
        // 子控件不走 ToHtml，所以「渲染过就登记」这条钩子必须在这里也挂一次，
        // 否则只有最外层那个控件能收到事件，嵌在 Div 里的按钮永远点不动。
        AttachToSession();
        RenderElement(builder);
    }

    /// <summary>追加一个经过 HTML 转义的属性。</summary>
    protected static void AppendAttribute(StringBuilder builder, string name, string value) =>
        builder.Append(' ').Append(name).Append("=\"").Append(WebUtility.HtmlEncode(value)).Append('"');

    /// <summary>追加一个数值属性（用不变文化，避免在阿拉伯语环境下写出本地数字）。</summary>
    protected static void AppendAttribute(StringBuilder builder, string name, int value) =>
        AppendAttribute(builder, name, value.ToString(CultureInfo.InvariantCulture));

    private string BuildPlainText()
    {
        if (_children.Count == 0)
        {
            return InnerText;
        }

        var builder = new StringBuilder();
        foreach (var child in _children)
        {
            builder.Append(child.BuildPlainText());
        }

        return builder.ToString();
    }

    private void EmitChildRules(StringBuilder builder)
    {
        if (CssChildRules.Count == 0)
        {
            return;
        }

        // 规则要有前缀才能只作用于本控件的后代；没有 id 就现场补一个。
        HtmlElement.ID ??= "lpctl-" + Interlocked.Increment(ref _idSeed).ToString(CultureInfo.InvariantCulture);
        builder.Append("<style>")
            .Append(CssChildRules.ToCss("#" + HtmlElement.ID + " "))
            .Append("</style>");
    }

    protected void AppendCommonAttributes(StringBuilder builder, HashSet<string> written)
    {
        // 交互控件的 id 在这里现场分配：必须早于 id 属性的输出，
        // 才能保证「页面上那个 id」与「事件回传时报的 id」是同一个。
        var renderedId = EnsureRenderedId();

        if (HtmlElement.ID is { Length: > 0 } id)
        {
            AppendIfNew(builder, written, "id", id);
        }

        if (renderedId is not null)
        {
            // 结果区脚本只认带这个属性的元素；没有它，点一下什么都不会发生（也不会报错）。
            AppendIfNew(builder, written, "data-lp-ctl", renderedId);
        }

        var cssClass = BuildCssClass();
        if (cssClass.Length > 0)
        {
            AppendIfNew(builder, written, "class", cssClass);
        }

        var style = BuildStyle();
        if (style.Length > 0)
        {
            AppendIfNew(builder, written, "style", style);
        }

        if (TabIndex is { } tabIndex)
        {
            AppendIfNew(builder, written, "tabindex", tabIndex.ToString(CultureInfo.InvariantCulture));
        }

        if (!Enabled)
        {
            AppendIfNew(builder, written, "aria-disabled", "true");

            // 原生表单元素（button / input / select / textarea）认这个属性，
            // 非表单元素（div / span）忽略它 —— 多输出一个无害的属性，
            // 好过在每个派生类里各判一次「我是不是表单元素」。
            AppendIfNew(builder, written, "disabled", "disabled");
        }

        AppendElementAttributes(builder, written);
    }

    /// <summary>把 <see cref="Core.HtmlElement"/> 上的自定义属性写进开始标签；已输出过的名字跳过。</summary>
    private void AppendElementAttributes(StringBuilder builder, HashSet<string> written)
    {
        foreach (var attribute in HtmlElement.Attributes)
        {
            // 与 id / class / style / href 这些结构化入口重名时只留结构化那一份：
            // 输出两遍后浏览器取第一个，表现为「脚本设的东西不生效」。
            if (written.Add(attribute.Key))
            {
                AppendAttribute(builder, attribute.Key, attribute.Value);
            }
        }
    }

    /// <summary>写一个属性并登记名字；同名（忽略大小写）时静默跳过。</summary>
    protected static void AppendIfNew(StringBuilder builder, HashSet<string> written, string name, string value)
    {
        if (written.Add(name))
        {
            AppendAttribute(builder, name, value);
        }
    }

    private string BuildCssClass()
    {
        var parts = new List<string>(4) { "lp-control" };
        if (AdditionalCssClass is { Length: > 0 } additional)
        {
            parts.Add(additional);
        }

        if (!string.IsNullOrWhiteSpace(CssClass))
        {
            parts.Add(CssClass);
        }

        if (!Enabled)
        {
            parts.Add("lp-disabled");
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// 派生类自带的 CSS 类名（<c>lp-checkbox</c> / <c>lp-textbox</c> …）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="CssClass"/> 分开的原因：「脚本设的类名」和「控件自己的类名」是两个来源，
    /// 合成一个字段的话，脚本赋一次值就把控件的样式甩掉了。
    /// </remarks>
    protected virtual string? AdditionalCssClass => null;

    private string BuildStyle()
    {
        var style = _styles.ToCss();
        return Visible ? style : style + "display:none;";
    }
}
