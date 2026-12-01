using LinqCode.Abstractions.Results;

namespace LINQPad.Controls;

/// <summary>
/// <see cref="Control"/> 的事件面：对外暴露的事件、触发它们的 protected 方法、
/// 以及把结果区送来的事件应用到控件上的分派逻辑。
/// </summary>
/// <remarks>
/// 【为什么单独一片】事件相关的代码有二十多个成员，但逻辑只有一条：
/// 「结果区送来 <see cref="ControlEvent"/> → 更新状态 → 触发对应事件」。
/// 与渲染、集合、命令通道放在同一个文件里时，改渲染的人要跨过一整片事件声明才能看到
/// 下一个渲染成员。
/// <para>
/// 【为什么基类只认九种事件里的五种】文本 / 勾选 / 选中 / 数值这几类要落到具体控件才有意义
/// （文本框才知道「文本」是什么），基类不做猜测 —— 猜错了会把 <c>TextInput</c>
/// 当成 <c>Change</c> 派发出去，脚本收到的事件名是错的。
/// </para>
/// </remarks>
public partial class Control
{
    /// <summary>点击。</summary>
    public event EventHandler? Click;

    /// <summary>获得焦点。</summary>
    public event EventHandler? GotFocus;

    /// <summary>失去焦点。</summary>
    public event EventHandler? LostFocus;

    /// <summary>元素即将渲染。</summary>
    public event EventHandler? Rendering;

    /// <summary>元素在结果区渲染完成。</summary>
    public event EventHandler? Ready;

    /// <summary>处理器里抛出的未捕获异常会送到这里（参考实现的同名事件）。</summary>
    public event ThreadExceptionEventHandler? UnhandledException;

    /// <summary>是否绑了任意处理器（保活判断用；派生类覆写时要把自己的事件也算进去）。</summary>
    internal virtual bool HasHandlers =>
        Click is not null || GotFocus is not null || LostFocus is not null || Ready is not null;

    /// <summary>是否绑了点击处理器（派生类据此决定要不要回传点击）。</summary>
    /// <remarks>
    /// 事件只能在声明类型里读，所以这个判断不能写在派生类里（<c>link.Click is not null</c> 编不过）。
    /// </remarks>
    internal bool HasClickHandler => Click is not null;

    /// <summary>触发 <see cref="Click"/>（由 <see cref="ApplyEvent"/> 与派生类调用）。</summary>
    protected void OnClick() => Click?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="GotFocus"/>。</summary>
    protected void OnGotFocus() => GotFocus?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="LostFocus"/>。</summary>
    protected void OnLostFocus() => LostFocus?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="Ready"/>（元素在结果区渲染完成时）。</summary>
    protected void OnReady() => Ready?.Invoke(this, EventArgs.Empty);

    /// <summary>触发 <see cref="UnhandledException"/>。</summary>
    /// <param name="exception">要上报的异常。</param>
    protected void OnUnhandledException(Exception exception) =>
        UnhandledException?.Invoke(this, new ThreadExceptionEventArgs(exception));

    /// <summary>
    /// 把一条来自结果区的事件应用到本控件：先同步状态，再触发处理器。
    /// </summary>
    /// <remarks>
    /// 【顺序不能反】处理器里读 <c>textBox.Text</c> 必须读到<b>新</b>值 ——
    /// 参考实现里浏览器早就把值改了，脚本读到的是用户刚输入的内容。
    /// 先触发再同步，脚本作者会看到「输入框显示 abc、Text 还是空」，
    /// 而这种错只在真点一下时才出现，单测发现不了。
    /// </remarks>
    /// <param name="controlEvent">事件载荷。</param>
    internal virtual void ApplyEvent(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);
        switch (controlEvent.Kind)
        {
            case ControlEventKind.Click:
                OnClick();
                break;
            case ControlEventKind.Focus:
                OnGotFocus();
                break;
            case ControlEventKind.Blur:
                OnLostFocus();
                break;
            case ControlEventKind.Ready:
                _isReady = true;
                OnReady();
                break;
            default:
                // 文本 / 勾选 / 选中 / 数值这几类只有具体控件认得，基类不做猜测。
                break;
        }
    }
}
