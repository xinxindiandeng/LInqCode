using LinqCode.Abstractions.Results;

namespace LINQPad.Controls;

/// <summary>
/// 文件选择（参考实现的 <c>FilePicker</c>）：选完文件后把<b>文件名</b>回传。
/// </summary>
/// <remarks>
/// 【只回传文件名，不回传内容】参考实现的 <c>FilePicker</c> 也是靠 <c>Text</c> 暴露选择结果。
/// 把文件字节塞进消息有两条硬伤：一是大文件会把 WebView 与管道一起噎住，
/// 二是结果区 JS 读文件要靠 <c>FileReader</c> 的异步回调，那条链一旦中途失败
/// 就是「选完没反应且无提示」。需要内容请让脚本用 <see cref="Control.Tag"/> 记路径自行读取。
/// <para>
/// 【浏览器里选不到真实路径】<c>input[type=file]</c> 的 <c>value</c> 永远是
/// <c>C:\fakepath\xxx.txt</c>（安全限制），拿到的是文件名而不是路径。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var picker = new FilePicker();
/// picker.TextInput += (_, _) =&gt; picker.Text.Dump();
/// picker.Dump();
/// </code>
/// </example>
public class FilePicker : Control
{
    /// <summary>构造一个未选择文件的文件框。</summary>
    public FilePicker()
        : base("input")
    {
        HtmlElement["type"] = "file";
        Text = string.Empty;
    }

    /// <summary>文本变化（选完文件时触发一次）。</summary>
    public event EventHandler? TextInput;

    /// <summary>已选文件名；未选择时为空串。</summary>
    public string Text
    {
        get => HtmlElement["data-lp-file"] ?? string.Empty;
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                HtmlElement.SetAttribute("data-lp-file", string.Empty);
                return;
            }

            HtmlElement["data-lp-file"] = value;
        }
    }

    /// <inheritdoc />
    internal override bool IsInteractive => true;

    /// <inheritdoc />
    internal override bool HasHandlers => base.HasHandlers || TextInput is not null;

    /// <inheritdoc />
    protected override string? AdditionalCssClass => "lp-file";

    /// <inheritdoc />
    internal override void ApplyEvent(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);
        if (controlEvent.Kind != ControlEventKind.File)
        {
            base.ApplyEvent(controlEvent);
            return;
        }

        Text = controlEvent.Text ?? string.Empty;
        TextInput?.Invoke(this, EventArgs.Empty);
    }
}
