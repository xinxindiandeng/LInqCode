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
        AppendCommonAttributes(builder);
        RenderAttributes(builder);
        builder.Append('>');
        RenderBody(builder);
        builder.Append("</").Append(TagName).Append('>');
    }

    /// <summary>触发 <see cref="Rendering"/>；由 <see cref="RenderElement"/> 在拼标记前调用。</summary>
    protected void OnRendering() => Rendering?.Invoke(this, EventArgs.Empty);

    /// <summary>追加元素特有的属性（<c>href</c> / <c>colspan</c> / …）。</summary>
    protected virtual void RenderAttributes(StringBuilder builder)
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
    internal void RenderInto(StringBuilder builder) => RenderElement(builder);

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

    protected void AppendCommonAttributes(StringBuilder builder)
    {
        if (HtmlElement.ID is { Length: > 0 } id)
        {
            AppendAttribute(builder, "id", id);
        }

        var cssClass = BuildCssClass();
        if (cssClass.Length > 0)
        {
            AppendAttribute(builder, "class", cssClass);
        }

        var style = BuildStyle();
        if (style.Length > 0)
        {
            AppendAttribute(builder, "style", style);
        }

        if (TabIndex is { } tabIndex)
        {
            AppendAttribute(builder, "tabindex", tabIndex);
        }

        if (!Enabled)
        {
            AppendAttribute(builder, "aria-disabled", "true");
        }
    }

    private string BuildCssClass()
    {
        var parts = new List<string>(4) { "lp-control" };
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

    private string BuildStyle()
    {
        var style = _styles.ToCss();
        return Visible ? style : style + "display:none;";
    }
}
