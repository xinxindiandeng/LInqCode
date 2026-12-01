namespace LINQPad.Controls;

/// <summary>按钮（参考实现的 <c>Button</c>）：点一下就在脚本线程上跑回调。</summary>
/// <remarks>
/// 【为什么回调参数是 <c>Action&lt;Button&gt;</c> 而不是 <c>EventHandler</c>】
/// 参考实现的签名就是这样，旧脚本写的是 <c>b =&gt; b.Text = "已点"</c>。
/// 这里把两者都留着：构造参数走 <c>Action</c>，<see cref="Control.Click"/> 事件照常可订阅。
/// <para>
/// 【渲染成原生 <c>&lt;button&gt;</c>】不是 <c>div</c> 加样式：原生按钮自带键盘可达性
/// （空格/回车触发）、禁用态与焦点环，自己仿一套必然漏掉其中几样。
/// </para>
/// <para>
/// 【<c>type="button"</c> 不能省】不给 type 的 <c>&lt;button&gt;</c> 在 form 里默认是 submit，
/// 会把整页导航掉 —— 结果区里点一下就白屏，且看不出原因。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var button = new Button("查询", b =&gt; b.Text = "查询中…");
/// button.Dump();
/// </code>
/// </example>
public class Button : Control
{
    /// <summary>用按钮文字与点击回调构造。</summary>
    /// <param name="initialText">按钮文字。</param>
    /// <param name="onClick">点击回调；<see langword="null"/> 表示先建好再订阅事件。</param>
    public Button(string? initialText = null, Action<Button>? onClick = null)
        : base("button")
    {
        HtmlElement["type"] = "button";
        Text = initialText ?? string.Empty;
        if (onClick is not null)
        {
            Click += (_, _) => onClick(this);
        }
    }

    /// <summary>按钮文字（会被转义）。</summary>
    public string Text
    {
        get => InnerText;
        set => InnerText = value ?? string.Empty;
    }

    /// <inheritdoc />
    internal override bool IsInteractive => true;
}
