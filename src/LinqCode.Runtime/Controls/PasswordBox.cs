namespace LINQPad.Controls;

/// <summary>
/// 密码框（参考实现的 <c>PasswordBox</c>）：与 <see cref="TextBox"/> 唯一差别是渲染成
/// <c>type="password"</c>。
/// </summary>
/// <remarks>
/// 【为什么不加密传输】结果区与本进程同权限，回传走的是本机进程内通道或命名管道；
/// 需要防的是「密码显示在屏幕上」，不是「管道被窃听」。
/// 真正敏感的场景应该用宿主的凭据管理，而不是往结果区里贴。
/// </remarks>
public class PasswordBox : TextBox
{
    /// <summary>用初始文本、宽度与输入回调构造。</summary>
    /// <param name="initialText">初始文本。</param>
    /// <param name="width">CSS 宽度。</param>
    /// <param name="onTextInput">输入回调。</param>
    public PasswordBox(string? initialText = null, string? width = null, Action<TextBox>? onTextInput = null)
        : base(initialText, width, onTextInput)
    {
        HtmlElement["type"] = "password";
    }
}
