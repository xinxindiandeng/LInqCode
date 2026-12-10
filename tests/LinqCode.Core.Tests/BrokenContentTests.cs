using LinqCode.Core.Results;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 自带 HTML 的内容渲染失败时，对象图应当降级成一条说明，而不是把异常抛给查询执行器。
/// </summary>
/// <remarks>
/// 这类内容来自用户代码（控件、<c>Util.ToHtmlString</c>），抛异常是常见的事：
/// 图片源类型不对、表格列非法。异常冒泡会让整个查询被记成 FAILED、已写出的结果全部作废。
/// </remarks>
public sealed class BrokenContentTests
{
    [Fact]
    public void FailingHtmlContentBecomesAnErrorNode()
    {
        var node = new ObjectNodeBuilder().Build(new ExplodingContent(), new BuildOptions());

        var html = Assert.IsType<HtmlNode>(node);
        Assert.Contains("lp-render-error", html.Html, StringComparison.Ordinal);
        Assert.Contains("画不出来", html.Html, StringComparison.Ordinal);
        Assert.Contains("画不出来", html.PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public void ErrorNodeEscapesTheReason()
    {
        // 异常消息里可能有引号与尖括号（用户自己的路径、XML 片段），原样拼进 HTML 会破坏页面结构。
        var node = new ObjectNodeBuilder().Build(new ExplodingContent("<script>"), new BuildOptions());

        var html = Assert.IsType<HtmlNode>(node);
        Assert.DoesNotContain("<script>", html.Html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void HealthyContentStillRendersAsBefore()
    {
        var node = new ObjectNodeBuilder().Build(new FixedContent(), new BuildOptions());

        var html = Assert.IsType<HtmlNode>(node);
        Assert.Equal("<b>ok</b>", html.Html);
        Assert.Equal("ok", html.PlainText);
    }

    private sealed class ExplodingContent(string? message = null) : IHtmlContent
    {
        public string ToHtml() => throw new InvalidOperationException(message ?? "画不出来");

        public string ToPlainText() => throw new InvalidOperationException(message ?? "画不出来");
    }

    private sealed class FixedContent : IHtmlContent
    {
        public string ToHtml() => "<b>ok</b>";

        public string ToPlainText() => "ok";
    }
}
