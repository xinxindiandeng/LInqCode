using System.Text;

namespace LINQPad.Controls;

/// <summary>内嵌框架（参考实现的 <c>IFrame</c>）：要么给一段内联 HTML，要么给一个本地页面地址。</summary>
/// <remarks>
/// 【只放内联 HTML 与本地页面】参考实现可以指向任意网址。这里对 <c>http:</c> / <c>https:</c>
/// 一律拒绝：结果区 WebView 没有出网白名单，一个 iframe 就等于让脚本能悄悄装载并渲染远端页面。
/// 需要展示远端内容时，先自己取回 HTML，再用 <c>srcdoc</c> 形态塞进来。
/// <para>
/// 【Avalonia 端没有 iframe】<c>HtmlDumpParser</c> 只认识表格 / 异常 / 图片，iframe 会被降级成
/// 后代文字（通常就是空的）。这是既有的能力差异，不是本控件的缺陷。
/// </para>
/// </remarks>
public class IFrame : Control
{
    /// <summary>空框架。</summary>
    public IFrame()
        : base("iframe")
    {
        Styles["border"] = "0";
    }

    /// <summary>用一段内联 HTML 构造。</summary>
    /// <param name="html">内联 HTML（写进 <c>srcdoc</c>）。</param>
    /// <param name="autoSize">是否按内容自适应高度。</param>
    /// <remarks>
    /// <c>autoSize</c> 需要读回文档高度，那要 JS 桥。这里退化成 <c>height:100%</c>：
    /// 框架会撑满父容器而不是按内容长高，样式上仍然可用。
    /// </remarks>
    public IFrame(string html, bool autoSize)
        : this(html, "100%", autoSize ? "100%" : "150")
    {
    }

    /// <summary>用一段内联 HTML 与尺寸构造。</summary>
    public IFrame(string html, string width, string height)
        : this()
    {
        SrcDoc = html;
        Width = width;
        Height = height;
    }

    /// <summary>用本地页面地址与尺寸构造。</summary>
    /// <param name="uri">本地文件 URI。</param>
    /// <param name="width">宽度（CSS 值）。</param>
    /// <param name="height">高度（CSS 值）。</param>
    public IFrame(Uri uri, string width, string height)
        : this()
    {
        ArgumentNullException.ThrowIfNull(uri);
        Src = uri.IsFile ? uri.AbsoluteUri : throw new ArgumentException(
            $"只支持本地页面（file: URI），收到 {uri.Scheme}: 地址；结果区不加载远程页面。",
            nameof(uri));
        Width = width;
        Height = height;
    }

    /// <summary>框架地址（只接受 <c>file:</c> 与 <c>data:</c>）。</summary>
    public string Src
    {
        get => HtmlElement["src"] ?? string.Empty;
        set
        {
            if (value.Length > 0
                && Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && !uri.IsFile
                && !value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"只支持本地页面或 data: 内联内容，收到 {uri.Scheme}: 地址；结果区不加载远程页面。",
                    nameof(value));
            }

            HtmlElement["src"] = value;
        }
    }

    /// <summary>内联 HTML（写进 <c>srcdoc</c>，优先于 <see cref="Src"/>）。</summary>
    public string SrcDoc
    {
        get => HtmlElement["srcdoc"] ?? string.Empty;
        set => HtmlElement["srcdoc"] = value;
    }

    /// <summary>宽度（CSS 值）。</summary>
    public string Width
    {
        get => Styles["width"] ?? string.Empty;
        set => Styles["width"] = value;
    }

    /// <summary>高度（CSS 值）。</summary>
    public string Height
    {
        get => Styles["height"] ?? string.Empty;
        set => Styles["height"] = value;
    }

    /// <inheritdoc />
    protected override void RenderElement(StringBuilder builder)
    {
        builder.Append("<iframe");
        RenderAttributesWithCommon(builder);
        builder.Append("></iframe>");
    }

    /// <inheritdoc />
    protected override void RenderAttributes(StringBuilder builder, HashSet<string> written)
    {
        if (HtmlElement["src"] is { Length: > 0 } src)
        {
            AppendIfNew(builder, written, "src", src);
        }

        if (HtmlElement["srcdoc"] is { Length: > 0 } srcDoc)
        {
            AppendIfNew(builder, written, "srcdoc", srcDoc);
        }
    }
}
