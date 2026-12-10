using System.Xml.Linq;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LINQPad.Controls;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 控件的 HTML 产物与脚本侧的默认 using：两者都属于「照 LINQPad 写法写就应该能用」。
/// </summary>
public sealed class ControlMarkupTests
{
    [Fact]
    public void HyperlinkWritesHrefOnce()
    {
        // HRef 的 setter 同时写进了 HtmlElement.Attributes；按「已输出名字」去重之后
        // 标签里只能有一个 href。两个同名属性浏览器取第一个，看是能用，但严格解析器会报错。
        var html = new Hyperlink("站点", "https://example.com").ToHtml();

        Assert.Equal(1, Count(html, "href="));
    }

    [Fact]
    public void IFrameWritesSrcDocOnce()
    {
        var frame = new IFrame { SrcDoc = "<p>hi</p>" };

        var html = frame.ToHtml();

        Assert.Equal(1, Count(html, "srcdoc="));
    }

    [Fact]
    public void TextInputIsAVoidElement()
    {
        // <input> 没有内容也没有闭合标签：输出 </input> 在浏览器里是垃圾，
        // 在严格 XML 解析器（以及 Arc 自己的遍历器）里是错误。
        var html = new TextBox("值").ToHtml();

        Assert.Contains("<input", html, StringComparison.Ordinal);
        Assert.DoesNotContain("</input>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckBoxAlsoStaysVoid()
    {
        var html = new CheckBox("选项").ToHtml();

        Assert.DoesNotContain("</input>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageStaysSelfClosing()
    {
        var html = new Image("data:image/png;base64,AAAA", ScaleMode.Unscaled).ToHtml();

        Assert.Contains("<img", html, StringComparison.Ordinal);
        Assert.DoesNotContain("</img>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void UserAttributesStillReachTheTag()
    {
        // 去重只针对「重名」：用户在 Attributes 里加的东西必须照常输出。
        var box = new TextBox("值");
        box.HtmlElement["data-role"] = "search";

        var html = box.ToHtml();

        Assert.Contains("data-role=\"search\"", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 无 using 的控件脚本必须能编译 —— 真实 LINQPad 脚本从来不写 using。
    /// </summary>
    /// <remarks>
    /// 这一条曾经红过：控件放在 <c>LINQPad.Controls</c> 命名空间，而默认 using 里没有它，
    /// 于是「一个用尽 7 个交互控件的脚本」整篇 CS0246。测试工程自己写了 using，
    /// 所以之前的控件用例全绿也说明不了真实脚本能编过。
    /// </remarks>
    [Fact]
    public async Task ControlsCompileWithoutExplicitUsings()
    {
        var document = QueryDocument.Parse("""
            var text = new TextBox("输入");
            var button = new Button("点我", b => { });
            var link = new Hyperlink("站点", "https://example.com");
            var check = new CheckBox("选项");
            var radio = new RadioButton("单选");
            var select = new SelectBox(new[] { "a", "b" });
            var area = new TextArea("多行");
            var image = new Image("data:image/png;base64,AAAA", ScaleMode.Unscaled);

            new object[] { text, button, link, check, radio, select, area, image }.Dump();
            """);

        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));

        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.True(
            compiled.IsSuccess,
            string.Join(Environment.NewLine, compiled.Diagnostics.Select(diagnostic => diagnostic.Message)));
    }

    [Fact]
    public void EveryControlProducesWellFormedMarkup()
    {
        // 严格解析一次：属性重复（href 输出两遍）、void 元素带闭合标签、属性值没转义，
        // 这三类问题在浏览器里「看着没事」，在严格解析器上直接是硬失败。
        // 逐条断言而不是整组一次，报错时能看出是哪个控件坏了。
        Control[] controls =
        [
            new Button("按钮"),
            new TextBox("文本"),
            new CheckBox("勾选"),
            new RadioButton("单选"),
            new SelectBox(new[] { "一", "二" }),
            new TextArea("多行"),
            new Hyperlink("站点", "https://example.com"),
            new IFrame { SrcDoc = "<p>hi</p>" },
            new Image("data:image/png;base64,AAAA", ScaleMode.Unscaled),
            new Div("容器"),
            new Span("行内"),
        ];

        foreach (var control in controls)
        {
            var html = control.ToHtml();
            var error = Record.Exception(() => XDocument.Parse("<root>" + html + "</root>"));

            Assert.True(
                error is null,
                $"{control.GetType().Name} 的标记不是合法 XML：{error?.Message}{Environment.NewLine}{html}");
        }
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = 0; (index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0; index += value.Length)
        {
            count++;
        }

        return count;
    }
}
